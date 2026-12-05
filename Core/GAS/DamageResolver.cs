using System;
using System.Collections.Generic;
using BattleSystemECS.Components;

namespace BattleSystemECS.Core.GAS
{
    public enum DamageRejectionReason { None, InvalidSource, InvalidTarget, NonFiniteAmount, NonPositiveAmount, TargetAlreadyDead, Invulnerable, InvalidOwner, UnsupportedDamageType, UnsupportedAmountStage, UnsupportedFlags, UnsupportedCommitBoundary, RequestQueueOverflow, UnconsumedRequests }
    public readonly struct DamageApplyResult
    {
        public readonly bool Accepted; public readonly float Applied; public readonly float ShieldAbsorbed; public readonly bool DeathQueued; public readonly bool Deferred; public readonly DamageRejectionReason Reason;
        public DamageApplyResult(bool accepted, float applied, float shieldAbsorbed, bool deathQueued, DamageRejectionReason reason, bool deferred = false) { Accepted = accepted; Applied = applied; ShieldAbsorbed = shieldAbsorbed; DeathQueued = deathQueued; Deferred = deferred; Reason = reason; }
    }

    /// <summary>统一伤害规则入口；旧的 int 入口只应通过此 adapter 到达这里。</summary>
    public sealed class DamageResolver
    {
        public const int MaxProvenanceDepth = 4;
        // 容量合同：事件容量 = 单请求最多事实数 × pending 上限 + 关键预留，满 pending 批次提交不会吃掉死亡结算预留。
        // 证据：mode 4（10K 全在玩家射程）每帧约 10,020 个伤害请求；4096 时每帧溢出 5924。
        public const int MaxPendingRequests = 16384;
        public const int MaxEventsPerRequest = 3; // HitConfirmed + DamageApplied + 致死 DeathQueued
        public const int ReservedCriticalEvents = 64;
        public const int EventCapacity = MaxPendingRequests * MaxEventsPerRequest + ReservedCriticalEvents;
        private readonly ComponentStore _store;
        public GameplayEventQueue Events { get; } = new GameplayEventQueue(EventCapacity, ReservedCriticalEvents);
        public int EventOverflowCount => Events.OverflowCount;
        public CommandRejection LastEventRejection => Events.LastRejection;
        private int _eventPublicationFailed;
        private int _eventPublicationFailureCount;
        public bool LastEventPublicationFailed { get { _store.AssertOwnerThread(); return _eventPublicationFailed != 0; } }
        public int EventPublicationFailures { get { _store.AssertOwnerThread(); return _eventPublicationFailureCount; } }
        private int _lastCommittedBoundary = (int)DamageCommitBoundary.GameplayResolve;
        private long _requestsValidated, _requestsFastPath, _factsPublished, _acceptedCount;
        public DamageCommitBoundary LastCommittedBoundary { get { _store.AssertOwnerThread(); return (DamageCommitBoundary)_lastCommittedBoundary; } }
        public long RequestsValidated { get { _store.AssertOwnerThread(); return _requestsValidated; } }
        public long RequestsFastPath { get { _store.AssertOwnerThread(); return _requestsFastPath; } }
        public long FactsPublished { get { _store.AssertOwnerThread(); return _factsPublished; } }
        public long AcceptedCount { get { _store.AssertOwnerThread(); return _acceptedCount; } }
        private long _rejectedCount, _unconsumedRequestCount, _staleHandleRejectedCount;
        private readonly long[] _rejectionsByReason = new long[Enum.GetValues(typeof(DamageRejectionReason)).Length];
        private int _requestOverflowCount, _peakPendingRequestCount;
        public long RejectedCount { get { _store.AssertOwnerThread(); return _rejectedCount; } }
        public long StaleHandleRejectedCount { get { _store.AssertOwnerThread(); return _staleHandleRejectedCount; } }
        public long GetRejectionCount(DamageRejectionReason reason)
        {
            _store.AssertOwnerThread();
            int index = (int)reason;
            return (uint)index < (uint)_rejectionsByReason.Length
                ? _rejectionsByReason[index]
                : 0L;
        }
        private DamageRejectionReason _lastRejection;
        public DamageRejectionReason LastRejection { get { _store.AssertOwnerThread(); return _lastRejection; } }
        private bool _diagnosticsEnabled;
        public bool DiagnosticsEnabled
        {
            get { _store.AssertOwnerThread(); return _diagnosticsEnabled; }
            set { _store.AssertOwnerThread(); _diagnosticsEnabled = value; }
        }
        // 测试/诊断观察点：事实进入队列后立即调用。
        /// <summary>
        /// HitConfirmed, DamageApplied and (for lethal hits) DeathQueued are
        /// published and state-committed before this synchronous observer is
        /// called exactly once with the HitConfirmed fact.
        /// </summary>
        public Action<GameplayEvent> EventObserver
        {
            get { _store.AssertOwnerThread(); return _eventObserver; }
            set { _store.AssertOwnerThread(); _eventObserver = value; }
        }
        private Action<GameplayEvent> _eventObserver;

        private Action<long, bool> _beforeStateCommit;
        internal Action<long, bool> BeforeStateCommit
        {
            get { _store.AssertOwnerThread(); return _beforeStateCommit; }
            set { _store.AssertOwnerThread(); _beforeStateCommit = value; }
        }
        public int PendingRequestCount { get { _store.AssertOwnerThread(); return _pending.Count; } }
        public int PeakPendingRequestCount { get { _store.AssertOwnerThread(); return _peakPendingRequestCount; } }
        public int RequestOverflowCount { get { _store.AssertOwnerThread(); return _requestOverflowCount; } }
        public int UnconsumedRequestCount { get { _store.AssertOwnerThread(); return (int)_unconsumedRequestCount; } }
        private int _earlyBoundaryClosed;
        private bool _deferred;
        private bool _isCommitting;
        // Pending and commit batches swap only on the owner thread.
        private List<DamageRequest> _pending = new List<DamageRequest>(256);
        // 边界提交批次复用缓冲；CommitBoundary 由 _isCommitting 防重入，单缓冲安全。
        private List<DamageRequest> _commitBatch = new List<DamageRequest>(256);
        private sealed class CommitOrderComparer : IComparer<DamageRequest>
        {
            public static readonly CommitOrderComparer Instance = new CommitOrderComparer();
            public int Compare(DamageRequest left, DamageRequest right) => CompareCommitOrder(in left, in right);
        }
        private static int CompareCommitOrder(in DamageRequest left, in DamageRequest right)
        {
            int c = left.Sequence.CompareTo(right.Sequence);
            if (c != 0) return c;
            c = left.Target.Index.CompareTo(right.Target.Index);
            if (c != 0) return c;
            return left.Source.Index.CompareTo(right.Source.Index);
        }
        private bool AllPendingAt(DamageCommitBoundary boundary)
        {
            for (int i = 0; i < _pending.Count; i++)
                if (_pending[i].CommitBoundary != boundary) return false;
            return true;
        }
        // 严格递增（无相等键）时排序结果唯一，跳过排序不改变提交顺序；有相等键仍走原排序。
        private static bool IsStrictlyCommitOrdered(List<DamageRequest> batch)
        {
            for (int i = 1; i < batch.Count; i++)
            {
                DamageRequest previous = batch[i - 1];
                DamageRequest current = batch[i];
                if (CompareCommitOrder(in previous, in current) >= 0) return false;
            }
            return true;
        }
        internal void ResetDiagnostics() { _store.AssertOwnerThread(); _requestsValidated = 0; _requestsFastPath = 0; _factsPublished = 0; }
        internal void MarkEventPublicationFailure(bool failed)
        {
            _store.AssertOwnerThread();
            if (!failed) return;
            _eventPublicationFailureCount++;
            _eventPublicationFailed = 1;
        }
        public DamageResolver(ComponentStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            Events.AttachOwner(_store);
        }
        internal bool CanAccept(int requestCount, int criticalEventCount)
        {
            _store.AssertOwnerThread();
            if (requestCount < 0 || criticalEventCount < 0 || !Events.CanPublish(criticalEventCount, true)) return false;
            if (!_deferred) return true;
            return _pending.Count <= MaxPendingRequests - requestCount;
        }
        internal void BeginFrame()
        {
            _store.AssertOwnerThread();
            _eventPublicationFailed = 0;
            _lastCommittedBoundary = (int)DamageCommitBoundary.EarlyResolve;
            _earlyBoundaryClosed = 0;
            if (_pending.Count == 0) return;
            _unconsumedRequestCount += _pending.Count;
            RecordRejection(DamageRejectionReason.UnconsumedRequests, _pending.Count);
            _pending.Clear();
        }

        private void SetRejection(DamageRejectionReason reason) { _lastRejection = reason; }
        private void RecordRejection(DamageRejectionReason reason, int count = 1,
            HandleResolveFailure handleFailure = HandleResolveFailure.None)
        {
            if (count <= 0 || reason == DamageRejectionReason.None) return;
            _rejectedCount += count;
            _rejectionsByReason[(int)reason] += count;
            if (handleFailure == HandleResolveFailure.StaleGeneration)
                _staleHandleRejectedCount += count;
            SetRejection(reason);
        }
        private DamageApplyResult Reject(DamageRejectionReason reason,
            HandleResolveFailure handleFailure = HandleResolveFailure.None)
        {
            RecordRejection(reason, 1, handleFailure);
            return new DamageApplyResult(false, 0f, 0f, false, reason);
        }
        internal void EnableDeferred(bool value) { _store.AssertOwnerThread(); _deferred = value; }
        internal void RejectPending(DamageCommitBoundary boundary)
        {
            _store.AssertOwnerThread();
            int write = 0;
            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].CommitBoundary == boundary) { _unconsumedRequestCount++; RecordRejection(DamageRejectionReason.UnsupportedCommitBoundary); }
                else _pending[write++] = _pending[i];
            }
            if (write < _pending.Count) _pending.RemoveRange(write, _pending.Count - write);
        }
        /// <summary>BuildPhase 拒绝敌方目标伤害，避免死亡队列跨帧遗留。</summary>
        internal void RejectPendingEnemyDamage()
        {
            _store.AssertOwnerThread();
            int write = 0;
            for (int i = 0; i < _pending.Count; i++)
            {
                var request = _pending[i];
                bool enemy = _store.TryResolve(request.Target, out int target, out _) && _store.EnemyActive[target];
                if (enemy) { _unconsumedRequestCount++; RecordRejection(DamageRejectionReason.UnsupportedCommitBoundary); }
                else _pending[write++] = request;
            }
            if (write < _pending.Count) _pending.RemoveRange(write, _pending.Count - write);
        }
        internal void RejectAllPending()
        {
            _store.AssertOwnerThread();
            int count = _pending.Count;
            if (count == 0) return;
            _unconsumedRequestCount += count;
            RecordRejection(DamageRejectionReason.UnsupportedCommitBoundary, count);
            _pending.Clear();
        }
        // 帧调度器在阶段末显式提交边界，供诊断与后续排队消费者观察。
        internal void CommitBoundary(DamageCommitBoundary boundary)
        {
            _store.AssertOwnerThread();
            if (_isCommitting) return;
            _lastCommittedBoundary = (int)boundary;
            if (_pending.Count == 0) { if (boundary == DamageCommitBoundary.EarlyResolve) _earlyBoundaryClosed = 1; return; }
            // 先摘出当前批次再提交；提交期间产生的新请求继续延迟到下一边界，避免递归执行。
            List<DamageRequest> batch = _commitBatch;
            batch.Clear();
            if (AllPendingAt(boundary))
            {
                // 生产常态：全部请求同一边界，直接互换列表，_pending 变为空的旧批次缓冲。
                _commitBatch = _pending;
                _pending = batch;
                batch = _commitBatch;
            }
            else
            {
                int write = 0;
                for (int i = 0; i < _pending.Count; i++)
                {
                    if (_pending[i].CommitBoundary == boundary) batch.Add(_pending[i]);
                    else _pending[write++] = _pending[i];
                }
                if (write < _pending.Count) _pending.RemoveRange(write, _pending.Count - write);
            }
            if (!IsStrictlyCommitOrdered(batch)) batch.Sort(CommitOrderComparer.Instance);
            _isCommitting = true;
            try
            {
                if (EventObserver == null)
                {
                    // Fast path when no observer can reenter the resolver.
                    for (int i = 0; i < batch.Count; i++)
                    {
                        DamageRequest request = batch[i];
                        if (PreValidate(in request, false).Accepted) CommitOwned(in request, out _);
                    }
                }
                else
                {
                    for (int i = 0; i < batch.Count; i++) TryApplyInternal(batch[i], false, bypassDeferred: true);
                }
            }
            finally { _isCommitting = false; batch.Clear(); }
            if (boundary == DamageCommitBoundary.EarlyResolve) _earlyBoundaryClosed = 1;
        }
        public DamageApplyResult TryApply(DamageRequest request) => TryApplyInternal(request, false, bypassDeferred: false);
        internal DamageApplyResult TryApplyValidated(DamageRequest request) => TryApplyInternal(request, true, bypassDeferred: false);
        private DamageApplyResult TryApplyInternal(DamageRequest request, bool validated, bool bypassDeferred)
        {
            _store.AssertOwnerThread();
            DamageApplyResult preValidation = PreValidate(in request, validated);
            if (!preValidation.Accepted) return preValidation;
            if (_deferred && !bypassDeferred)
            {
                DamageApplyResult validation = ValidateLiveRequest(request, out _);
                if (!validation.Accepted) return validation;
                if (_pending.Count >= MaxPendingRequests) { _requestOverflowCount++; return Reject(DamageRejectionReason.RequestQueueOverflow); }
                _pending.Add(request);
                if (_pending.Count > _peakPendingRequestCount)
                    _peakPendingRequestCount = _pending.Count;
                return new DamageApplyResult(true, 0f, 0f, false, DamageRejectionReason.None, deferred: true);
            }
            DamageApplyResult result;
            GameplayEvent hitFact;
            result = CommitOwned(in request, out hitFact);
            if (!result.Accepted) return result;
            // 公开回调必须位于提交锁外；状态与事实均已提交，重入不会阻塞同一提交单元。
            EventObserver?.Invoke(hitFact);
            return result;
        }

        /// <summary>不依赖实体状态的请求形状校验；Accepted=true 表示通过。</summary>
        private DamageApplyResult PreValidate(in DamageRequest request, bool validated)
        {
            if (DiagnosticsEnabled) { if (validated) _requestsFastPath++; else _requestsValidated++; }
            if (float.IsNaN(request.RawAmount) || float.IsInfinity(request.RawAmount)) return Reject(DamageRejectionReason.NonFiniteAmount);
            if (request.RawAmount <= 0f) return Reject(DamageRejectionReason.NonPositiveAmount);
            if (!IsSupportedDamageType(request.DamageType)) return Reject(DamageRejectionReason.UnsupportedDamageType);
            if (request.AmountStage != DamageAmountStage.Raw && request.AmountStage != DamageAmountStage.PostCrit && request.AmountStage != DamageAmountStage.PostMitigation) return Reject(DamageRejectionReason.UnsupportedAmountStage);
            if ((request.Flags & ~(DamageFlags.IgnoreInvulnerability | DamageFlags.IgnoreShield | DamageFlags.IgnoreArmor | DamageFlags.IgnoreResistance | DamageFlags.Execute | DamageFlags.Reflect | DamageFlags.Transfer)) != DamageFlags.None) return Reject(DamageRejectionReason.UnsupportedFlags);
            if ((request.Flags & (DamageFlags.Reflect | DamageFlags.Transfer)) != DamageFlags.None && request.ParentSequence == request.Sequence)
                return Reject(DamageRejectionReason.UnsupportedFlags);
            if ((request.Flags & (DamageFlags.Reflect | DamageFlags.Transfer)) != DamageFlags.None && request.ProvenanceDepth > MaxProvenanceDepth)
                return Reject(DamageRejectionReason.UnsupportedFlags);
            if (request.CommitBoundary != DamageCommitBoundary.GameplayResolve && request.CommitBoundary != DamageCommitBoundary.EarlyResolve) return Reject(DamageRejectionReason.UnsupportedCommitBoundary);
            if (request.OwnerPlayerId < 0 || request.OwnerPlayerId >= ComponentStore.MAX_PLAYERS) return Reject(DamageRejectionReason.InvalidOwner);
            return new DamageApplyResult(true, 0f, 0f, false, DamageRejectionReason.None);
        }

        /// <summary>Owner-thread live check, state commit and ordered publication of critical facts.</summary>
        private DamageApplyResult CommitOwned(in DamageRequest request, out GameplayEvent hitFact)
        {
            hitFact = new GameplayEvent(GameplayEventType.HitConfirmed, request.Source, request.Target, default(EffectHandle), request.Effect, request.Flags, request.Sequence, request.ParentSequence, provenanceId: request.ProvenanceId, provenanceDepth: request.ProvenanceDepth, ownerPlayerId: request.OwnerPlayerId);
            DamageApplyResult validation = ValidateLiveRequest(request, out int target);
            if (!validation.Accepted) return validation;
            float beforeHealth = _store.EnemyHealth[target];
            float beforeShield = _store.EnemyShield[target];
            float beforeMaxHealth = _store.EnemyMaxHealth[target];
            float beforeMana = _store.EnemyCurrentMana[target];
            ElementType beforeElementStatus = _store.EnemyElementStatus[target];
            int elementBase = target * 4;
            float beforeElement0 = _store.EnemyElementTimer[elementBase];
            float beforeElement1 = _store.EnemyElementTimer[elementBase + 1];
            float beforeElement2 = _store.EnemyElementTimer[elementBase + 2];
            float beforeElement3 = _store.EnemyElementTimer[elementBase + 3];
            int beforePendingShieldBreaks = _store.PendingShieldBreaks.Count;
        BeforeStateCommit?.Invoke(request.Sequence, false);
            float damage = request.RawAmount;
            if (request.AmountStage != DamageAmountStage.PostMitigation && request.DamageType != DamageType.True)
            {
                if (request.DamageType == DamageType.Physical && (request.Flags & DamageFlags.IgnoreArmor) == 0 && _store.EnemyArmor[target] > 0f)
                    damage *= 100f / (100f + _store.EnemyArmor[target]);
                if ((request.Flags & DamageFlags.IgnoreResistance) == 0)
                {
                    if (request.DamageType == DamageType.Magic) damage *= 1f - Clamp01(_store.EnemyMagicResist[target]);
                    else if (request.DamageType == DamageType.Fire) damage *= 1f - Clamp01(_store.EnemyFireResist[target]);
                    else if (request.DamageType == DamageType.Ice) damage *= 1f - Clamp01(_store.EnemyIceResist[target]);
                    else if (request.DamageType == DamageType.Lightning) damage *= 1f - Clamp01(_store.EnemyLightningResist[target]);
                    else if (request.DamageType == DamageType.Holy) damage *= 1f - Clamp01(_store.EnemyHolyResist[target]);
                    damage *= 1f - Clamp01(_store.EnemyDamageResistance[target]);
                }
            }
            _store.ResourceResolver.ApplyEnemyDamageResourcesUnderCommitLock(target, damage, request.ElementType, (request.Flags & DamageFlags.IgnoreShield) != 0, (request.Flags & DamageFlags.Execute) != 0);
            float applied = Math.Max(0f, beforeHealth - _store.EnemyHealth[target]);
            float absorbed = Math.Max(0f, beforeShield - _store.EnemyShield[target]);
            bool death = _store.EnemyHealth[target] <= 0f;
            if (death) _store.ResourceResolver.ClampEnemyHealthAtZero(target);
            var damageFact = new GameplayEvent(GameplayEventType.DamageApplied, request.Source, request.Target, default(EffectHandle), request.Effect, request.Flags, request.Sequence, request.ParentSequence, provenanceId: request.ProvenanceId, provenanceDepth: request.ProvenanceDepth, ownerPlayerId: request.OwnerPlayerId);
            bool published = death
                ? Events.TryPublishBatch(hitFact, damageFact, new GameplayEvent(GameplayEventType.DeathQueued, request.Source, request.Target, default(EffectHandle), request.Effect, request.Flags, request.Sequence, request.ParentSequence, provenanceId: request.ProvenanceId, provenanceDepth: request.ProvenanceDepth, ownerPlayerId: request.OwnerPlayerId), true)
                : Events.TryPublishBatch(hitFact, damageFact, true);
            if (!published)
            {
                _store.EnemyHealth[target] = beforeHealth;
                _store.EnemyShield[target] = beforeShield;
                _store.EnemyMaxHealth[target] = beforeMaxHealth;
                _store.EnemyCurrentMana[target] = beforeMana;
                _store.EnemyElementStatus[target] = beforeElementStatus;
                _store.EnemyElementTimer[elementBase] = beforeElement0;
                _store.EnemyElementTimer[elementBase + 1] = beforeElement1;
                _store.EnemyElementTimer[elementBase + 2] = beforeElement2;
                _store.EnemyElementTimer[elementBase + 3] = beforeElement3;
                if (_store.PendingShieldBreaks.Count > beforePendingShieldBreaks)
                    _store.PendingShieldBreaks.RemoveRange(beforePendingShieldBreaks, _store.PendingShieldBreaks.Count - beforePendingShieldBreaks);
                return Reject(DamageRejectionReason.RequestQueueOverflow);
            }
            if (death) _store.QueueEnemyDeath(target, request.OwnerPlayerId, request.Sequence, request.Source);
            if (DiagnosticsEnabled) _factsPublished += death ? 3 : 2;
            _acceptedCount++;
            return new DamageApplyResult(true, applied, absorbed, death, DamageRejectionReason.None);
        }

        private DamageApplyResult ValidateLiveRequest(DamageRequest request, out int target)
        {
            target = -1;
            if (!_store.TryResolve(request.Source, out _, out HandleResolveFailure sourceFailure) && !request.AllowMissingSource)
                return Reject(DamageRejectionReason.InvalidSource, sourceFailure);
            if (!_store.TryResolve(request.Target, out target, out HandleResolveFailure targetFailure))
            {
                if (ComponentStore.IsValidEntity(request.Target.Index) &&
                    _store.GetEntityHandle(request.Target.Index).Equals(request.Target) &&
                    _store.EnemyActive[request.Target.Index] &&
                    (_store.EnemyHealth[request.Target.Index] <= 0f || _store.IsEnemyPendingDeath(request.Target.Index)))
                    return Reject(DamageRejectionReason.TargetAlreadyDead);
                return Reject(DamageRejectionReason.InvalidTarget, targetFailure);
            }
            if (request.CommitBoundary == DamageCommitBoundary.EarlyResolve && _earlyBoundaryClosed != 0)
                return Reject(DamageRejectionReason.UnsupportedCommitBoundary);
            _lastCommittedBoundary = (int)request.CommitBoundary;
            if (!_store.EnemyActive[target] || _store.EnemyHealth[target] <= 0f || _store.IsEnemyPendingDeath(target))
                return Reject(DamageRejectionReason.TargetAlreadyDead);
            if (_store.EnemyIsInvulnerable[target] && (request.Flags & DamageFlags.IgnoreInvulnerability) == 0)
                return Reject(DamageRejectionReason.Invulnerable);
            if (request.DamageType != DamageType.True && (_store.EnemyDamageImmunityMask[target] & (int)request.DamageType) != 0)
                return Reject(DamageRejectionReason.Invulnerable);
            return new DamageApplyResult(true, 0f, 0f, false, DamageRejectionReason.None);
        }

        private static bool IsSupportedDamageType(DamageType type)
        {
            int value = (int)type;
            return value == (int)DamageType.Physical || value == (int)DamageType.Magic || value == (int)DamageType.Fire || value == (int)DamageType.Ice || value == (int)DamageType.Lightning || value == (int)DamageType.True || value == (int)DamageType.Holy;
        }
        private static float Clamp01(float value) => value <= 0f ? 0f : value >= 1f ? 1f : value;
    }
}
