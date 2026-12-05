using System;
using System.Collections.Generic;
using BattleSystemECS.Core;
using BattleSystemECS.Components;

namespace BattleSystemECS.Core.GAS
{
    public enum ResourceKind { CurrentHealth, MaxHealth, Shield, Mana, Gold }
    public enum ResourceRejectionReason { None, UnknownResource, InvalidValue, InvalidTarget, InvalidSource, InvalidOwner, UnsupportedOperation, InvalidOperation, TargetAlreadyDead, RequestQueueOverflow, UnconsumedRequests, Insufficient }
    public readonly struct ResourceApplyResult
    {
        public readonly bool Accepted; public readonly float Applied; public readonly bool Deferred; public readonly ResourceRejectionReason Reason;
        public ResourceApplyResult(bool accepted, float applied, ResourceRejectionReason reason, bool deferred = false) { Accepted = accepted; Applied = applied; Deferred = deferred; Reason = reason; }
    }

    public readonly struct ResourcePolicy
    {
        public readonly ResourceKind Kind;
        public readonly bool AllowsNegative;
        public readonly bool ClampToMaximum;
        public ResourcePolicy(ResourceKind kind, bool allowsNegative = false, bool clampToMaximum = true)
        { Kind = kind; AllowsNegative = allowsNegative; ClampToMaximum = clampToMaximum; }
        public float Clamp(float value, float maximum)
        { if (!AllowsNegative && value < 0f) value = 0f; return ClampToMaximum ? Math.Min(value, Math.Max(0f, maximum)) : value; }
    }

    /// <summary>唯一可变资源写入边界。普通属性聚合器不会写资源列。</summary>
    public sealed class ResourceResolver
    {
        // 容量合同同 DamageResolver：事件容量 = 单请求最多事实数 × pending 上限 + 关键预留。
        // 证据：mode 4 随机事件对 10K 敌人群体治疗，4096 时该帧溢出 5904。
        public const int MaxPendingRequests = 16384;
        public const int MaxEventsPerRequest = 2; // 资源事实 + 致死 DeathQueued
        public const int ReservedCriticalEvents = 64;
        public const int EventCapacity = MaxPendingRequests * MaxEventsPerRequest + ReservedCriticalEvents;
        private readonly ComponentStore _store;
        private ResourceRejectionReason _lastRejectionReason;
        public ResourceRejectionReason LastRejectionReason => _lastRejectionReason;
        private int _rejectedCount, _requestOverflowCount, _unconsumedRequestCount, _eventPublicationFailed, _eventPublicationFailureCount;
        private int _staleHandleRejectedCount, _peakPendingRequestCount;
        private readonly int[] _rejectionsByReason = new int[Enum.GetValues(typeof(ResourceRejectionReason)).Length];
        public int RejectedCount => _rejectedCount;
        public int StaleHandleRejectedCount => _staleHandleRejectedCount;
        public int GetRejectionCount(ResourceRejectionReason reason)
        {
            int index = (int)reason;
            return (uint)index < (uint)_rejectionsByReason.Length
                ? _rejectionsByReason[index]
                : 0;
        }
        public GameplayEventQueue Events { get; } = new GameplayEventQueue(EventCapacity, ReservedCriticalEvents);
        // The hook observes the owner-thread commit section (legacy second flag remains true).
        internal Action<long, bool> BeforeStateCommit { get; set; }
        public int EventOverflowCount => Events.OverflowCount;
        public CommandRejection LastEventRejection => Events.LastRejection;
        public bool LastEventPublicationFailed => _eventPublicationFailed != 0;
        public int EventPublicationFailures => _eventPublicationFailureCount;
        private bool _deferred;
        private bool _isCommitting;
        private List<ResourceRequest> _pendingEarly = new List<ResourceRequest>(32);
        private List<ResourceRequest> _pendingGameplay = new List<ResourceRequest>(512);
        private readonly List<ResourceRequest> _pendingOther = new List<ResourceRequest>();
        private List<ResourceRequest> _commitBatch = new List<ResourceRequest>(512);
        private int _pendingCount;
        public int PendingRequestCount => _pendingCount;
        public int PeakPendingRequestCount => _peakPendingRequestCount;
        public int RequestOverflowCount => _requestOverflowCount;
        public int UnconsumedRequestCount => _unconsumedRequestCount;
        public ResourceResolver(ComponentStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            Events.AttachOwner(_store);
        }
        internal bool CanAccept(int requestCount, int criticalEventCount)
        {
            if (requestCount < 0 || criticalEventCount < 0 || !Events.CanPublish(criticalEventCount, true)) return false;
            if (!_deferred) return true;
            return _pendingCount <= MaxPendingRequests - requestCount;
        }

        internal bool CanApplyPlayerDamage(PlayerDamageRequest request)
        {
            if (!_store.TryResolve(request.Source, out _, out _) ||
                !_store.TryResolve(request.Target, out int targetId, out _) ||
                (uint)targetId >= ComponentStore.MAX_PLAYERS || !_store.PositionActive[targetId] ||
                _store.PlayerCurrentHealth[targetId] <= 0f || request.OwnerPlayerId != targetId ||
                request.RawAmount <= 0f || float.IsNaN(request.RawAmount) || float.IsInfinity(request.RawAmount))
                return false;
            return true;
        }

        internal ResourceApplyResult TryApply(PlayerDamageRequest request)
        {
            _store.AssertOwnerThread();
            if (!CanApplyPlayerDamage(request))
            {
                RecordRejection(ResourceRejectionReason.InvalidTarget);
                return new ResourceApplyResult(false, 0f, ResourceRejectionReason.InvalidTarget);
            }
            int playerId = request.Target.Index;
            float beforeHealth = _store.PlayerCurrentHealth[playerId];
            float beforeShield = _store.PlayerShield[playerId];
            float beforeManaShield = _store.PlayerManaShield[playerId];
            bool beforeManaShieldTriggered = _store.PlayerManaShieldTriggered[playerId];
            int beforeReincarnationCharges = _store.PlayerReincarnationCharges[playerId];
            bool beforeHasReincarnated = _store.PlayerHasReincarnated[playerId];
            _store.DecreasePlayerHealth(playerId, request.RawAmount);
            float applied = Math.Max(0f, beforeHealth - _store.PlayerCurrentHealth[playerId]) +
                            Math.Max(0f, beforeShield - _store.PlayerShield[playerId]);
            var damage = new GameplayEvent(GameplayEventType.DamageApplied, request.Source, request.Target,
                request.Sequence, ownerPlayerId: request.OwnerPlayerId);
            bool lethal = _store.PlayerCurrentHealth[playerId] <= 0f;
            bool published = lethal
                ? Events.TryPublishBatch(damage, new GameplayEvent(GameplayEventType.DeathQueued,
                    request.Source, request.Target, request.Sequence, ownerPlayerId: request.OwnerPlayerId), true)
                : Events.TryPublishBatch(damage, true);
            if (published) return new ResourceApplyResult(true, applied, ResourceRejectionReason.None);
            _store.PlayerCurrentHealth[playerId] = beforeHealth;
            _store.PlayerShield[playerId] = beforeShield;
            _store.PlayerManaShield[playerId] = beforeManaShield;
            _store.PlayerManaShieldTriggered[playerId] = beforeManaShieldTriggered;
            _store.PlayerReincarnationCharges[playerId] = beforeReincarnationCharges;
            _store.PlayerHasReincarnated[playerId] = beforeHasReincarnated;
            RecordRejection(ResourceRejectionReason.RequestQueueOverflow);
            return new ResourceApplyResult(false, 0f, ResourceRejectionReason.RequestQueueOverflow);
        }

        internal ResourceApplyResult TryApply(ShieldRequest request, int ownerPlayerId)
        {
            _store.AssertOwnerThread();
            ResourceApplyResult RejectShield(ResourceRejectionReason reason)
            {
                RecordRejection(reason);
                return new ResourceApplyResult(false, 0f, reason);
            }

            if (ownerPlayerId < 0 || ownerPlayerId >= ComponentStore.MAX_PLAYERS)
                return RejectShield(ResourceRejectionReason.InvalidOwner);
            if (request.Amount <= 0f || request.Duration < 0f ||
                float.IsNaN(request.Amount) || float.IsInfinity(request.Amount) ||
                float.IsNaN(request.Duration) || float.IsInfinity(request.Duration) || request.Clock != ClockId.Combat)
                return RejectShield(ResourceRejectionReason.InvalidValue);
            if (!_store.TryResolve(request.Source, out _, out _) ||
                !_store.TryResolve(request.Target, out int targetId, out _) ||
                (uint)targetId >= ComponentStore.MAX_PLAYERS || !_store.PositionActive[targetId])
                return RejectShield(ResourceRejectionReason.InvalidTarget);
            float before = _store.PlayerShield[targetId];
            float beforeDuration = _store.PlayerShieldDuration[targetId];
            _store.PlayerShield[targetId] = Math.Max(0f, before + request.Amount);
            if (request.Duration > beforeDuration) _store.PlayerShieldDuration[targetId] = request.Duration;
            if (Events.TryPublishBatch(new GameplayEvent(GameplayEventType.ShieldChanged, request.Source, request.Target,
                request.Sequence, ownerPlayerId: ownerPlayerId), true))
                return new ResourceApplyResult(true, _store.PlayerShield[targetId] - before, ResourceRejectionReason.None);
            _store.PlayerShield[targetId] = before;
            _store.PlayerShieldDuration[targetId] = beforeDuration;
            return RejectShield(ResourceRejectionReason.RequestQueueOverflow);
        }

        internal void TickTimedShields(float deltaTime, ClockId clock)
        {
            _store.AssertOwnerThread();
            if (clock != ClockId.Combat || deltaTime <= 0f) return;
            for (int playerId = 0; playerId < ComponentStore.MAX_PLAYERS; playerId++)
            {
                float remaining = _store.PlayerShieldDuration[playerId];
                if (remaining <= 0f) continue;
                remaining -= deltaTime;
                if (remaining > 0f) { _store.PlayerShieldDuration[playerId] = remaining; continue; }
                var handle = _store.GetEntityHandle(playerId);
                float beforeShield = _store.PlayerShield[playerId];
                float beforeDuration = _store.PlayerShieldDuration[playerId];
                if (beforeShield > 0f && handle.IsValid && !Events.CanPublish(1, true))
                {
                    RecordRejection(ResourceRejectionReason.RequestQueueOverflow);
                    continue;
                }
                _store.PlayerShieldDuration[playerId] = 0f;
                if (beforeShield <= 0f) continue;
                _store.PlayerShield[playerId] = 0f;
                if (handle.IsValid && !PublishResourceFact(new GameplayEvent(GameplayEventType.ShieldChanged, handle, handle,
                    _store.AllocateGameplaySequence(playerId), ownerPlayerId: playerId)))
                {
                    _store.PlayerShield[playerId] = beforeShield;
                    _store.PlayerShieldDuration[playerId] = beforeDuration;
                }
            }
        }
        /// <summary>提交独立的治疗请求；治疗不是通用资源写入。</summary>
        public ResourceApplyResult TryApply(HealRequest request)
        {
            _store.AssertOwnerThread();
            if (request.RawAmount <= 0f || float.IsNaN(request.RawAmount) || float.IsInfinity(request.RawAmount))
            { RecordRejection(ResourceRejectionReason.InvalidValue); return new ResourceApplyResult(false, 0f, ResourceRejectionReason.InvalidValue); }
            return TryApply(request.AllowMissingSource
                ? ResourceRequest.ForPersistentEffect(request.Source, request.Target, new AttributeKey(3), request.RawAmount, request.Sequence, request.OwnerPlayerId)
                : new ResourceRequest(request.Source, request.Target, new AttributeKey(3), request.RawAmount, request.Sequence, request.OwnerPlayerId));
        }
        private void SetRejection(ResourceRejectionReason reason) { _lastRejectionReason = reason; }
        private void RecordRejection(ResourceRejectionReason reason, int count = 1,
            HandleResolveFailure handleFailure = HandleResolveFailure.None)
        {
            if (count <= 0 || reason == ResourceRejectionReason.None) return;
            _rejectedCount += count;
            _rejectionsByReason[(int)reason] += count;
            if (handleFailure == HandleResolveFailure.StaleGeneration)
                _staleHandleRejectedCount += count;
            SetRejection(reason);
        }
        internal void BeginFrame()
        {
            _store.AssertOwnerThread();
            SetRejection(ResourceRejectionReason.None);
            _eventPublicationFailed = 0;
            if (_pendingCount != 0)
            {
                _unconsumedRequestCount += _pendingCount;
                RecordRejection(ResourceRejectionReason.UnconsumedRequests, _pendingCount);
                ClearPending();
            }
        }
        internal void EnableDeferred(bool value) { _store.AssertOwnerThread(); _deferred = value; }

        private void ClearPending()
        {
            _pendingEarly.Clear();
            _pendingGameplay.Clear();
            _pendingOther.Clear();
            _pendingCount = 0;
        }

        internal void RejectPendingEnemyDamage()
        {
            _store.AssertOwnerThread();
            RejectPendingEnemyDamage(_pendingEarly);
            RejectPendingEnemyDamage(_pendingGameplay);
            RejectPendingEnemyDamage(_pendingOther);
        }

        private void RejectPendingEnemyDamage(List<ResourceRequest> pending)
        {
            int write = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                var request = pending[i];
                bool enemyDamage = request.Resource.Value == 3 && request.Delta < 0f &&
                    _store.TryResolve(request.Target, out int target, out _) && _store.EnemyActive[target];
                if (enemyDamage)
                {
                    _pendingCount--;
                    _unconsumedRequestCount++;
                    RecordRejection(ResourceRejectionReason.UnsupportedOperation);
                }
                else pending[write++] = request;
            }
            if (write < pending.Count) pending.RemoveRange(write, pending.Count - write);
        }

        internal void RejectAllPending()
        {
            _store.AssertOwnerThread();
            if (_pendingCount == 0) return;
            _unconsumedRequestCount += _pendingCount;
            RecordRejection(ResourceRejectionReason.UnsupportedOperation, _pendingCount);
            ClearPending();
        }

        internal void CommitBoundary(DamageCommitBoundary boundary)
        {
            _store.AssertOwnerThread();
            if (_isCommitting) return;
            if (boundary == DamageCommitBoundary.EarlyResolve)
            {
                if (_pendingEarly.Count == 0) return;
                SwapCommitBatch(ref _pendingEarly);
            }
            else if (boundary == DamageCommitBoundary.GameplayResolve)
            {
                if (_pendingGameplay.Count == 0) return;
                SwapCommitBatch(ref _pendingGameplay);
            }
            else
            {
                // Preserve behavior for callers that pass a nonstandard enum value:
                // these requests do not drain at either normal graph boundary.
                int write = 0;
                for (int i = 0; i < _pendingOther.Count; i++)
                {
                    var request = _pendingOther[i];
                    if (request.CommitBoundary == boundary) _commitBatch.Add(request);
                    else _pendingOther[write++] = request;
                }
                if (_commitBatch.Count == 0) return;
                _pendingOther.RemoveRange(write, _pendingOther.Count - write);
            }

            List<ResourceRequest> batch = _commitBatch;
            _pendingCount -= batch.Count;
            _isCommitting = true;
            try
            {
                // Only a strictly increasing sequence may skip the legacy sort.
                // Equal sequences must retain the same comparer and List.Sort behavior.
                for (int i = 1; i < batch.Count; i++)
                {
                    if (batch[i-1].Sequence < batch[i].Sequence) continue;
                    batch.Sort(ComparePendingRequests);
                    break;
                }
                for (int i = 0; i < batch.Count;)
                {
                    if (BeforeStateCommit != null || Events.BeforeBatchPublish != null ||
                        !IsFastSelfHealRequest(batch[i]))
                    {
                        TryApply(batch[i++], allowDeferred: false);
                        continue;
                    }
                    int end = i + 1;
                    while (end < batch.Count && IsFastSelfHealRequest(batch[end])) end++;
                    if (end - i < 2 || !Events.CanPublish(end - i, true))
                    {
                        // The old path admits a prefix exactly up to capacity; never
                        // reject a whole batch merely because all its facts won't fit.
                        while (i < end) TryApply(batch[i++], allowDeferred: false);
                        continue;
                    }
                    while (i < end && TryCommitFastSelfHeal(batch[i])) i++;
                    // An abnormal/stale request can change the number of facts.
                    // Process this run's remaining tail generically, without rescanning it.
                    while (i < end) TryApply(batch[i++], allowDeferred: false);
                }
            }
            finally
            {
                batch.Clear();
                _isCommitting = false;
            }
        }

        private void SwapCommitBatch(ref List<ResourceRequest> bucket)
        {
            List<ResourceRequest> previous = _commitBatch;
            _commitBatch = bucket;
            bucket = previous;
        }

        private static int ComparePendingRequests(ResourceRequest left, ResourceRequest right)
        {
            int c = left.Sequence.CompareTo(right.Sequence);
            return c != 0 ? c : left.Target.Index.CompareTo(right.Target.Index);
        }

        private bool QueueValidatedRequest(in ResourceRequest request)
        {
            if (_pendingCount >= MaxPendingRequests)
            {
                _requestOverflowCount++;
                RecordRejection(ResourceRejectionReason.RequestQueueOverflow);
                return false;
            }
            if (request.CommitBoundary == DamageCommitBoundary.GameplayResolve) _pendingGameplay.Add(request);
            else if (request.CommitBoundary == DamageCommitBoundary.EarlyResolve) _pendingEarly.Add(request);
            else _pendingOther.Add(request);
            _pendingCount++;
            if (_pendingCount > _peakPendingRequestCount) _peakPendingRequestCount = _pendingCount;
            return true;
        }

        // The wave traversal and generated sequences are identical to repeated
        // ApplyEnemyResourceAuthority calls. Guard the fast shape, not game content.
        internal bool TryEnqueueHealWave(IReadOnlyList<int> activeIds, float amount)
        {
            _store.AssertOwnerThread();
            if (!_deferred || !Finite(amount) || amount <= 0f) return false;

            int count = activeIds.Count;
            for (int i = 0; i < count; i++)
            {
                int id = activeIds[i];
                if (id < 0) continue;
                EntityHandle handle = _store.GetEntityHandle(id);
                if (!handle.IsValid) continue;
                var request = new ResourceRequest(handle, handle, new AttributeKey(3), amount,
                    _store.AllocateGameplaySequence(id), ownerPlayerId: 0);
                if (_store.TryResolve(handle, out int target, out _) &&
                    _store.EnemyActive[target] && _store.EnemyHealth[target] > 0f)
                {
                    QueueValidatedRequest(request);
                }
                else TryApply(request, allowDeferred: true);
            }
            return true;
        }

        private static bool IsFastSelfHealRequest(in ResourceRequest request) =>
            request.CommitBoundary == DamageCommitBoundary.GameplayResolve &&
            request.Resource.Value == 3 && request.Operation == ResourceOperation.Add &&
            request.Delta > 0f && Finite(request.Delta) &&
            request.Source.Equals(request.Target) &&
            (uint)request.OwnerPlayerId < ComponentStore.MAX_PLAYERS;

        private bool TryCommitFastSelfHeal(in ResourceRequest request)
        {
            if (!_store.TryResolve(request.Target, out int target, out _) || !_store.EnemyActive[target])
                return false;
            float oldHp = _store.EnemyHealth[target];
            float maxHp = _store.EnemyMaxHealth[target];
            if (oldHp <= 0f || maxHp <= 0f || !Finite(oldHp) || !Finite(maxHp))
                return false;

            _store.EnemyHealth[target] = Clamp(oldHp + request.Delta, maxHp);
            // Authority publishes HealApplied even when health was already full.
            Events.AppendPreflightedCritical(new GameplayEvent(GameplayEventType.HealApplied,
                request.Source, request.Target, default(EffectHandle), default(EffectId), request.Sequence,
                provenanceId: request.ProvenanceId, ownerPlayerId: request.OwnerPlayerId));
            return true;
        }

        public ResourceApplyResult TryApply(ResourceRequest request) => TryApply(request, allowDeferred: true);
        /// <summary>Spend 与能力退款：跳过 deferred pending，当场改资源列并发布事实。</summary>
        internal ResourceApplyResult TryApplyImmediate(ResourceRequest request) => TryApply(request, allowDeferred: false);
        private ResourceApplyResult TryApply(ResourceRequest request, bool allowDeferred)
        {
            _store.AssertOwnerThread();
            ResourceApplyResult Reject(ResourceApplyResult result,
                HandleResolveFailure handleFailure = HandleResolveFailure.None)
            {
                RecordRejection(result.Reason, 1, handleFailure);
                return result;
            }
            if (request.Operation != ResourceOperation.Add && request.Operation != ResourceOperation.Set &&
                request.Operation != ResourceOperation.Spend)
                return Reject(new ResourceApplyResult(false, 0f, ResourceRejectionReason.InvalidOperation));
            ResourceKind kind;
            switch (request.Resource.Value)
            {
                case 2: kind = ResourceKind.MaxHealth; break;
                case 3: kind = ResourceKind.CurrentHealth; break;
                case 4: kind = ResourceKind.Gold; break;
                case 7: kind = ResourceKind.Mana; break;
                case 9: kind = ResourceKind.Shield; break;
                default: return Reject(new ResourceApplyResult(false, 0f, ResourceRejectionReason.UnknownResource));
            }
            if (float.IsNaN(request.Delta) || float.IsInfinity(request.Delta)) return Reject(new ResourceApplyResult(false, 0f, ResourceRejectionReason.InvalidValue));
            if (request.Operation == ResourceOperation.Spend && request.Delta <= 0f)
                return Reject(new ResourceApplyResult(false, 0f, ResourceRejectionReason.InvalidValue));
            if (request.Operation == ResourceOperation.Set && kind == ResourceKind.CurrentHealth && request.Delta < 0f)
                return Reject(new ResourceApplyResult(false, 0f, ResourceRejectionReason.UnsupportedOperation));
            // Spend 与能力退款必须当场原子改资源，不能进 deferred pending。
            if (_deferred && allowDeferred && request.Operation != ResourceOperation.Spend)
            {
                ResourceApplyResult deferredValidation = ValidateLiveResourceRequest(request, kind, out _, out _, out _);
                if (!deferredValidation.Accepted) return deferredValidation;
                if (!QueueValidatedRequest(request))
                    return new ResourceApplyResult(false, 0f, ResourceRejectionReason.RequestQueueOverflow);
                return new ResourceApplyResult(true, 0f, ResourceRejectionReason.None, deferred: true);
            }
            int targetId;
            bool isPlayer;
            bool isEnemy;
            int requiredEvents;
            ResourceApplyResult validation = ValidateLiveResourceRequest(request, kind, out targetId, out isPlayer, out isEnemy);
            if (!validation.Accepted) return validation;
            requiredEvents = isEnemy && kind == ResourceKind.CurrentHealth && request.Delta < 0f ? 2 : 1;
            BeforeStateCommit?.Invoke(request.Sequence, false);
            if (!Events.CanPublish(requiredEvents, true))
                return Reject(new ResourceApplyResult(false, 0f, ResourceRejectionReason.RequestQueueOverflow));
            float oldGold = isPlayer ? _store.PlayerGold[targetId] : 0f;
            float oldMana = isPlayer ? _store.PlayerMana[targetId] : 0f;
            float oldShield = isPlayer ? _store.PlayerShield[targetId] : 0f;
            float oldPlayerHealth = isPlayer ? _store.PlayerCurrentHealth[targetId] : 0f;
            float oldEnemyHealth = isEnemy ? _store.EnemyHealth[targetId] : 0f;
            float oldPlayerMaxHealth = isPlayer ? _store.PlayerMaxHealth[targetId] : 0f;
            float oldPlayerMaxMana = isPlayer ? _store.PlayerMaxMana[targetId] : 0f;
            float oldEnemyShield = isEnemy ? _store.EnemyShield[targetId] : 0f;
            float oldEnemyMaxHealth = isEnemy ? _store.EnemyMaxHealth[targetId] : 0f;
            float oldEnemyMana = isEnemy ? _store.EnemyCurrentMana[targetId] : 0f;
            float applied;
            if (request.Operation == ResourceOperation.Spend)
            {
                applied = ApplySpend(targetId, kind, isPlayer, isEnemy, request.Delta);
                if (float.IsNaN(applied))
                    return Reject(new ResourceApplyResult(false, 0f, ResourceRejectionReason.Insufficient));
            }
            else if (isEnemy)
            {
                applied = ApplyEnemyResource(targetId, kind, request.Delta, request.Operation);
            }
            else
            {
                switch (kind)
                {
                    case ResourceKind.CurrentHealth: applied = request.Operation == ResourceOperation.Set ? SetCurrentHealth(targetId, request.Delta) : ApplyCurrentHealthDelta(targetId, request.Delta); break;
                    case ResourceKind.MaxHealth: applied = request.Operation == ResourceOperation.Set ? SetMaxHealth(targetId, request.Delta) : SetMaxHealth(targetId, _store.PlayerMaxHealth[targetId] + request.Delta); break;
                    case ResourceKind.Gold: applied = request.Operation == ResourceOperation.Set ? SetGold(targetId, request.Delta) : ApplyGold(targetId, request.Delta); break;
                    case ResourceKind.Mana: applied = request.Operation == ResourceOperation.Set ? SetMana(targetId, request.Delta) : ApplyMana(targetId, request.Delta); break;
                    default: applied = request.Operation == ResourceOperation.Set ? SetShield(targetId, request.Delta) : ApplyShield(targetId, request.Delta); break;
                }
            }
            var type = request.Operation == ResourceOperation.Spend ? GameplayEventType.ResourceChanged
                : kind == ResourceKind.CurrentHealth && request.Delta < 0f ? GameplayEventType.DamageApplied
                : kind == ResourceKind.CurrentHealth ? GameplayEventType.HealApplied
                : kind == ResourceKind.Shield ? GameplayEventType.ShieldChanged
                : GameplayEventType.ResourceChanged;
            var resourceFact = new GameplayEvent(type, request.Source, request.Target, default(EffectHandle), default(EffectId), request.Sequence, provenanceId: request.ProvenanceId, ownerPlayerId: request.OwnerPlayerId);
            bool lethal = isEnemy && kind == ResourceKind.CurrentHealth && _store.EnemyHealth[targetId] <= 0f;
            bool published = lethal
                ? Events.TryPublishBatch(resourceFact, new GameplayEvent(GameplayEventType.DeathQueued,
                    request.Source, request.Target, request.Sequence, ownerPlayerId: request.OwnerPlayerId), true)
                : Events.TryPublishBatch(resourceFact, true);
            if (!published)
            {
                if (isPlayer) { _store.PlayerGold[targetId] = oldGold; _store.PlayerMana[targetId] = oldMana; _store.PlayerShield[targetId] = oldShield; _store.PlayerCurrentHealth[targetId] = oldPlayerHealth; _store.PlayerMaxHealth[targetId] = oldPlayerMaxHealth; _store.PlayerMaxMana[targetId] = oldPlayerMaxMana; }
                if (isEnemy) { _store.EnemyHealth[targetId] = oldEnemyHealth; _store.EnemyShield[targetId] = oldEnemyShield; _store.EnemyMaxHealth[targetId] = oldEnemyMaxHealth; _store.EnemyCurrentMana[targetId] = oldEnemyMana; }
                return Reject(new ResourceApplyResult(false, 0f, ResourceRejectionReason.RequestQueueOverflow));
            }
            if (lethal)
            {
                _store.QueueEnemyDeath(targetId, request.OwnerPlayerId, request.Sequence, request.Source);
            }
            return new ResourceApplyResult(true, applied, ResourceRejectionReason.None);
        }

        private ResourceApplyResult ValidateLiveResourceRequest(ResourceRequest request, ResourceKind kind,
            out int targetId, out bool isPlayer, out bool isEnemy)
        {
            targetId = -1;
            isPlayer = false;
            isEnemy = false;
            if (!_store.TryResolve(request.Target, out targetId, out HandleResolveFailure failure))
            {
                if (ComponentStore.IsValidEntity(request.Target.Index) &&
                    _store.GetEntityHandle(request.Target.Index).Equals(request.Target) &&
                    _store.EnemyActive[request.Target.Index] &&
                    (_store.EnemyHealth[request.Target.Index] <= 0f || _store.IsEnemyPendingDeath(request.Target.Index)))
                    return RejectLive(ResourceRejectionReason.TargetAlreadyDead);
                return RejectLive(ResourceRejectionReason.InvalidTarget, failure);
            }
            if (!_store.TryResolve(request.Source, out _, out failure) && !request.AllowMissingSource)
                return RejectLive(ResourceRejectionReason.InvalidSource, failure);
            if (request.OwnerPlayerId < 0 || request.OwnerPlayerId >= ComponentStore.MAX_PLAYERS)
                return RejectLive(ResourceRejectionReason.InvalidOwner);
            isEnemy = ComponentStore.IsValidEntity(targetId) && _store.EnemyActive[targetId];
            isPlayer = !isEnemy && (uint)targetId < ComponentStore.MAX_PLAYERS && _store.PositionActive[targetId];
            if (!isPlayer && !isEnemy) return RejectLive(ResourceRejectionReason.InvalidTarget);
            if (isEnemy && (_store.EnemyHealth[targetId] <= 0f || _store.IsEnemyPendingDeath(targetId)))
                return RejectLive(ResourceRejectionReason.TargetAlreadyDead);
            if (isEnemy && kind == ResourceKind.Gold) return RejectLive(ResourceRejectionReason.UnsupportedOperation);
            return new ResourceApplyResult(true, 0f, ResourceRejectionReason.None);
        }

        private ResourceApplyResult RejectLive(ResourceRejectionReason reason,
            HandleResolveFailure failure = HandleResolveFailure.None)
        {
            RecordRejection(reason, 1, failure);
            return new ResourceApplyResult(false, 0f, reason);
        }
        public float Apply(ResourceRequest request)
        {
            var result = TryApply(request); if (!result.Accepted) return 0f; return result.Applied;
        }
        // DeathResolve 奖励写入是串行生命周期效果，统一使用 ResourceResolver 写入，
        // 并在 KillConfirmed 之前发布 ResourceChanged。
        internal float ApplyLifecycleGold(int playerId, float delta, EntityHandle source, long sequence, int ownerPlayerId)
        {
            _store.AssertOwnerThread();
            if (!Valid(playerId) || ownerPlayerId < 0 || ownerPlayerId >= ComponentStore.MAX_PLAYERS || !Finite(delta)) return 0f;
            if (!Events.CanPublish(1, true)) { RecordRejection(ResourceRejectionReason.RequestQueueOverflow); return 0f; }
            float before = _store.PlayerGold[playerId];
            float applied = ApplyGold(playerId, delta);
            if (!PublishResourceFact(new GameplayEvent(GameplayEventType.ResourceChanged, source, _store.GetEntityHandle(playerId), sequence, ownerPlayerId: ownerPlayerId)))
            { _store.PlayerGold[playerId] = before; return 0f; }
            return applied;
        }
        internal float StageLifecycleGold(int playerId, float delta, EntityHandle source, long sequence, int ownerPlayerId,
            GameplayEventQueue.GameplayEventReservation reservation)
        {
            _store.AssertOwnerThread();
            if (!Valid(playerId) || ownerPlayerId < 0 || ownerPlayerId >= ComponentStore.MAX_PLAYERS || !Finite(delta)) return 0f;
            float applied = ApplyGold(playerId, delta);
            reservation.StageSecond(new GameplayEvent(GameplayEventType.ResourceChanged, source,
                _store.GetEntityHandle(playerId), sequence, ownerPlayerId: ownerPlayerId));
            return applied;
        }
        internal float ApplyLifecycleMana(int playerId, float delta, EntityHandle source, long sequence, int ownerPlayerId)
        {
            _store.AssertOwnerThread();
            if (!Valid(playerId) || ownerPlayerId < 0 || ownerPlayerId >= ComponentStore.MAX_PLAYERS || !Finite(delta)) return 0f;
            if (!Events.CanPublish(1, true)) { RecordRejection(ResourceRejectionReason.RequestQueueOverflow); return 0f; }
            float before = _store.PlayerMana[playerId];
            float applied = ApplyMana(playerId, delta);
            if (!PublishResourceFact(new GameplayEvent(GameplayEventType.ResourceChanged, source, _store.GetEntityHandle(playerId), sequence, ownerPlayerId: ownerPlayerId)))
            { _store.PlayerMana[playerId] = before; return 0f; }
            return applied;
        }
        internal float StageLifecycleMana(int playerId, float delta, EntityHandle source, long sequence, int ownerPlayerId,
            GameplayEventQueue.GameplayEventReservation reservation)
        {
            _store.AssertOwnerThread();
            if (!Valid(playerId) || ownerPlayerId < 0 || ownerPlayerId >= ComponentStore.MAX_PLAYERS || !Finite(delta)) return 0f;
            float applied = ApplyMana(playerId, delta);
            reservation.StageSecond(new GameplayEvent(GameplayEventType.ResourceChanged, source,
                _store.GetEntityHandle(playerId), sequence, ownerPlayerId: ownerPlayerId));
            return applied;
        }
        private bool PublishResourceFact(GameplayEvent fact)
        {
            if (Events.TryPublish(fact, true)) return true;
            _eventPublicationFailureCount++;
            _eventPublicationFailed = 1;
            return false;
        }
        // 仅保留给旧存档/初始化适配；运行时资源变化必须提交 ResourceRequest。
        public float Heal(int playerId, float amount) { _store.AssertOwnerThread(); if (!Valid(playerId) || amount <= 0f || !Finite(amount)) return 0f; var old = _store.PlayerCurrentHealth[playerId]; var next = Clamp(old + amount, _store.PlayerMaxHealth[playerId]); _store.PlayerCurrentHealth[playerId] = next; return next - old; }
        public float ApplyShield(int playerId, float delta) { _store.AssertOwnerThread(); if (!Valid(playerId) || !Finite(delta)) return 0f; var old = _store.PlayerShield[playerId]; var next = Math.Max(0f, old + delta); _store.PlayerShield[playerId] = next; return next - old; }
        public float ApplyMana(int playerId, float delta) { _store.AssertOwnerThread(); if (!Valid(playerId) || !Finite(delta)) return 0f; var old = _store.PlayerMana[playerId]; var next = Clamp(old + delta, _store.PlayerMaxMana[playerId]); _store.PlayerMana[playerId] = next; return next - old; }
        public float ApplyGold(int playerId, float delta) { _store.AssertOwnerThread(); if (!Valid(playerId) || !Finite(delta)) return 0f; var old = _store.PlayerGold[playerId]; var next = Math.Max(0f, old + delta); _store.PlayerGold[playerId] = next; return next - old; }
        public float SetMaxHealth(int playerId, float value) { _store.AssertOwnerThread(); if (!Valid(playerId) || !Finite(value)) return 0f; var old = _store.PlayerMaxHealth[playerId]; var next = Math.Max(0f, value); _store.PlayerMaxHealth[playerId] = next; if (_store.PlayerCurrentHealth[playerId] > next) _store.PlayerCurrentHealth[playerId] = next; return next - old; }
        private float SetCurrentHealth(int id, float value) { if (!Valid(id) || !Finite(value)) return 0f; var old = _store.PlayerCurrentHealth[id]; var next = Clamp(value, _store.PlayerMaxHealth[id]); _store.PlayerCurrentHealth[id] = next; return next - old; }
        private float ApplyCurrentHealthDelta(int id, float delta) { if (!Valid(id) || !Finite(delta)) return 0f; var old = _store.PlayerCurrentHealth[id]; var next = Clamp(old + delta, _store.PlayerMaxHealth[id]); _store.PlayerCurrentHealth[id] = next; return next - old; }
        private float SetMana(int id, float value) { if (!Valid(id) || !Finite(value)) return 0f; var old = _store.PlayerMana[id]; var next = Clamp(value, _store.PlayerMaxMana[id]); _store.PlayerMana[id] = next; return next - old; }
        private float SetGold(int id, float value) { if (!Valid(id) || !Finite(value)) return 0f; var old = _store.PlayerGold[id]; var next = Math.Max(0f, value); _store.PlayerGold[id] = next; return next - old; }
        private float SetShield(int id, float value) { if (!Valid(id) || !Finite(value)) return 0f; var old = _store.PlayerShield[id]; var next = Math.Max(0f, value); _store.PlayerShield[id] = next; return next - old; }
        // 兼容旧战斗数值：死亡队列在帧末解析，允许 HP 暂时低于 0；ResourceRequest 路径仍执行资源夹紧。
        internal void ApplyEnemyHealthDamage(int id, float amount) { _store.AssertOwnerThread(); if (ComponentStore.IsValidEntity(id) && _store.EnemyActive[id] && Finite(amount)) _store.EnemyHealth[id] -= Math.Max(0f, amount); }
        internal void ClampEnemyHealthAtZero(int id) { _store.AssertOwnerThread(); if (ComponentStore.IsValidEntity(id) && _store.EnemyActive[id] && _store.EnemyHealth[id] < 0f) _store.EnemyHealth[id] = 0f; }
        internal void SetEnemyShield(int id, float value) { _store.AssertOwnerThread(); if (ComponentStore.IsValidEntity(id) && _store.EnemyActive[id] && Finite(value)) _store.EnemyShield[id] = Math.Max(0f, value); }
        // Legacy internal entry name retained for DamageResolver; owner-thread only.
        internal void ApplyEnemyDamageResourcesUnderCommitLock(int id, float damage, ElementType element, bool ignoreShield, bool execute)
            => ApplyEnemyDamageResourcesOwner(id, damage, element, ignoreShield, execute);
        private void ApplyEnemyDamageResourcesOwner(int id, float damage, ElementType element, bool ignoreShield, bool execute)
        {
            _store.AssertOwnerThread();
            if (!ComponentStore.IsValidEntity(id) || !_store.EnemyActive[id] || !Finite(damage) || damage <= 0f) return;
            float floor = _store.EnemyMinHealthFloor[id];
            if (!execute && floor > 0f && _store.EnemyMaxHealth[id] > 0f)
                damage = Math.Min(damage, Math.Max(0f, _store.EnemyHealth[id] - _store.EnemyMaxHealth[id] * floor));
            if (damage <= 0f) return;
            float shield = ignoreShield ? 0f : _store.EnemyShield[id];
            if (shield > 0f && element != ElementType.None && _store.EnemyShieldType[id] != ElementType.None)
                damage *= element == _store.EnemyShieldType[id] ? (_store.EnemyShieldWeakMult[id] > 0f ? _store.EnemyShieldWeakMult[id] : 2f) : (_store.EnemyShieldResistMult[id] > 0f ? _store.EnemyShieldResistMult[id] : 0.5f);
            if (ignoreShield) { ApplyEnemyHealthDamage(id, damage); return; }
            if (shield >= damage) { SetEnemyShield(id, shield - damage); return; }
            SetEnemyShield(id, 0f);
            ApplyEnemyHealthDamage(id, damage - shield);
            if (_store.EnemyShieldType[id] != ElementType.None)
            {
                var breakElement = _store.EnemyShieldBreakReaction[id];
                if (breakElement != ElementType.None)
                {
                    _store.EnemyElementStatus[id] |= breakElement;
                    int ordinal = breakElement == ElementType.Fire ? 0 : breakElement == ElementType.Ice ? 1 : breakElement == ElementType.Lightning ? 2 : breakElement == ElementType.Poison ? 3 : -1;
                    if (ordinal >= 0)
                    {
                        int offset = id * 4 + ordinal;
                        float duration = _store.EnemyShieldBreakElementDuration[id] > 0f ? _store.EnemyShieldBreakElementDuration[id] : 2f;
                        if (_store.EnemyElementTimer[offset] < duration) _store.EnemyElementTimer[offset] = duration;
                    }
                    _store.PendingShieldBreaks.Add(id);
                }
            }
        }
        /// <summary>
        /// 原子支付：不足即拒，实际扣减必须等于请求。不走夹紧。
        /// 失败返回 NaN。
        /// </summary>
        private float ApplySpend(int id, ResourceKind kind, bool isPlayer, bool isEnemy, float amount)
        {
            if (!Finite(amount) || amount <= 0f) return float.NaN;
            if (isPlayer)
            {
                switch (kind)
                {
                    case ResourceKind.CurrentHealth:
                        if (_store.PlayerCurrentHealth[id] < amount) return float.NaN;
                        _store.PlayerCurrentHealth[id] -= amount;
                        return -amount;
                    case ResourceKind.MaxHealth:
                        if (_store.PlayerMaxHealth[id] < amount) return float.NaN;
                        _store.PlayerMaxHealth[id] -= amount;
                        if (_store.PlayerCurrentHealth[id] > _store.PlayerMaxHealth[id])
                            _store.PlayerCurrentHealth[id] = _store.PlayerMaxHealth[id];
                        return -amount;
                    case ResourceKind.Gold:
                        if (_store.PlayerGold[id] < amount) return float.NaN;
                        _store.PlayerGold[id] -= amount;
                        return -amount;
                    case ResourceKind.Mana:
                        if (_store.PlayerMana[id] < amount) return float.NaN;
                        _store.PlayerMana[id] -= amount;
                        return -amount;
                    default:
                        if (_store.PlayerShield[id] < amount) return float.NaN;
                        _store.PlayerShield[id] -= amount;
                        return -amount;
                }
            }
            if (!isEnemy) return float.NaN;
            switch (kind)
            {
                case ResourceKind.CurrentHealth:
                    if (_store.EnemyHealth[id] < amount) return float.NaN;
                    _store.EnemyHealth[id] -= amount;
                    return -amount;
                case ResourceKind.MaxHealth:
                    if (_store.EnemyMaxHealth[id] < amount) return float.NaN;
                    _store.EnemyMaxHealth[id] -= amount;
                    if (_store.EnemyHealth[id] > _store.EnemyMaxHealth[id])
                        _store.EnemyHealth[id] = _store.EnemyMaxHealth[id];
                    return -amount;
                case ResourceKind.Mana:
                    if (_store.EnemyCurrentMana[id] < amount) return float.NaN;
                    _store.EnemyCurrentMana[id] -= amount;
                    return -amount;
                case ResourceKind.Shield:
                    if (_store.EnemyShield[id] < amount) return float.NaN;
                    _store.EnemyShield[id] -= amount;
                    return -amount;
                default:
                    return float.NaN;
            }
        }
        private float ApplyEnemyResource(int id, ResourceKind kind, float value, ResourceOperation operation)
        {
            if (!Finite(value)) return 0f;
            switch (kind)
            {
                case ResourceKind.CurrentHealth:
                    float oldHp = _store.EnemyHealth[id];
                    float nextHp = operation == ResourceOperation.Set ? Math.Min(Math.Max(0f, value), Math.Max(0f, _store.EnemyMaxHealth[id])) : Math.Min(Math.Max(0f, oldHp + value), Math.Max(0f, _store.EnemyMaxHealth[id]));
                    _store.EnemyHealth[id] = nextHp; return nextHp - oldHp;
                case ResourceKind.MaxHealth:
                    float oldMax = _store.EnemyMaxHealth[id];
                    float nextMax = operation == ResourceOperation.Set ? Math.Max(0f, value) : Math.Max(0f, oldMax + value);
                    _store.EnemyMaxHealth[id] = nextMax;
                    if (_store.EnemyHealth[id] > nextMax) _store.EnemyHealth[id] = nextMax;
                    return nextMax - oldMax;
                case ResourceKind.Mana:
                    float oldMana = _store.EnemyCurrentMana[id];
                    float nextMana = operation == ResourceOperation.Set ? Math.Max(0f, value) : Math.Max(0f, oldMana + value);
                    _store.EnemyCurrentMana[id] = nextMana; return nextMana - oldMana;
                case ResourceKind.Shield:
                    float oldShield = _store.EnemyShield[id];
                    float nextShield = operation == ResourceOperation.Set ? Math.Max(0f, value) : Math.Max(0f, oldShield + value);
                    _store.EnemyShield[id] = nextShield; return nextShield - oldShield;
                default: return 0f;
            }
        }
        private static float Clamp(float value, float max) => Math.Min(Math.Max(0f, value), Math.Max(0f, max));
        private static bool Valid(int playerId) => (uint)playerId < ComponentStore.MAX_PLAYERS;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static ResourcePolicy Policy(ResourceKind kind) => kind == ResourceKind.CurrentHealth
            ? new ResourcePolicy(kind, allowsNegative: false, clampToMaximum: true)
            : new ResourcePolicy(kind, allowsNegative: true, clampToMaximum: kind == ResourceKind.Mana);
    }
}
