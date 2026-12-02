using System;
using System.Collections.Generic;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>
    /// P2 / F11：入队预留、Spend 原子支付。Commit 先复查，再 Spend，再 CommitPlan；Plan 失败退款。
    /// 防假绿：同帧两技能超法力断言第二技能在入队时 Cost（看 PeekCost），
    /// 不是只看「第二份载荷没交上」——没有预留表时顺序 Spend 也会挡住第二份载荷。
    /// </summary>
    public sealed class AbilityCommitReservationTests
    {
        [Fact]
        public void SameFrameTwoAbilitiesOverMana_SecondRejectedAtEnqueue_FirstPayloadOnly()
        {
            var store = PlayerStore();
            store.DeferAbilityAndEffectCommit = true;
            store.PlayerMana[0] = 10f;
            int firstEnemy = store.AddEnemy(0, 0, 1f, 100f, 100f, 1f, 1, 1);
            int secondEnemy = store.AddEnemy(1, 0, 1f, 100f, 100f, 1f, 1, 1);
            var catalog = TwoDamageAbilities(6f, 6f);
            var cooldowns = new float[2];

            var first = GameplayAbilityRuntime.Activate(store, catalog, cooldowns,
                new AbilityActivationRequest(0, 0, 0f, firstEnemy, new AbilityId(0)));
            Assert.True(first.Accepted);
            Assert.Equal(1, store.AbilityRequests.Count);
            Assert.Equal(6f, store.AbilityCommitReservation.PeekCost(0, new AttributeKey(7)));

            var second = GameplayAbilityRuntime.Activate(store, catalog, cooldowns,
                new AbilityActivationRequest(0, 1, 0f, secondEnemy, new AbilityId(1)));
            Assert.False(second.Accepted);
            Assert.Equal(AbilityActivationRejectReason.Cost, second.Reason);
            Assert.Equal(1, store.AbilityRequests.Count);
            Assert.Equal(10f, store.PlayerMana[0]);
            Assert.Equal(100f, store.EnemyHealth[firstEnemy]);
            Assert.Equal(100f, store.EnemyHealth[secondEnemy]);

            Exception? thrown = Record.Exception(() => GameplayAbilityRuntime.CommitQueuedAbilities(store));
            Assert.Null(thrown);
            Assert.Equal(4f, store.PlayerMana[0]);
            Assert.Equal(95f, store.EnemyHealth[firstEnemy]);
            Assert.Equal(100f, store.EnemyHealth[secondEnemy]);
            Assert.True(store.AbilityCommitReservation.IsEmpty);
            Assert.Equal(0, store.AbilityRequests.Count);
            Assert.Contains(Enumerable.Range(0, store.DamageResolver.Events.Count),
                i => store.DamageResolver.Events.Get(i).Type == GameplayEventType.AbilityActivated);
            Assert.DoesNotContain(Enumerable.Range(0, store.DamageResolver.Events.Count),
                i => store.DamageResolver.Events.Get(i).Type == GameplayEventType.AbilityCancelled);
        }

        [Fact]
        public void HandlerCommitFailureAfterSpend_RefundsManaAndCancels()
        {
            var store = PlayerStore();
            store.DeferAbilityAndEffectCommit = true;
            store.ResourceResolver.EnableDeferred(true);
            store.PlayerMana[0] = 10f;
            int enemy = store.AddEnemy(0, 0, 1f, 100f, 100f, 1f, 1, 1);
            var catalog = Catalog(Execution(EffectPayloadKind.Damage, 5f, ExecutionOperation.ApplyDamage),
                costs: new[] { new CostDefinition(new AttributeKey(7), 6f) });
            var handler = new FailCommitHandler();
            Assert.True(GameplayAbilityRuntime.Activate(store, catalog, new float[1], Request(enemy), handler).Accepted);

            AbilityActivationResult committed = default;
            Exception? thrown = Record.Exception(() =>
                committed = GameplayAbilityRuntime.CommitQueuedAbilities(store));

            Assert.Null(thrown);
            Assert.False(committed.Accepted);
            Assert.Equal(AbilityActivationRejectReason.UnsupportedDefinition, committed.Reason);
            Assert.Equal(10f, store.PlayerMana[0]);
            Assert.Equal(0, store.ResourceResolver.PendingRequestCount);
            Assert.Equal(100f, store.EnemyHealth[enemy]);
            Assert.Contains(Enumerable.Range(0, store.DamageResolver.Events.Count),
                i => store.DamageResolver.Events.Get(i).Type == GameplayEventType.AbilityCancelled &&
                     store.DamageResolver.Events.Get(i).Reason == (int)AbilityActivationRejectReason.UnsupportedDefinition);
            Assert.DoesNotContain(Enumerable.Range(0, store.DamageResolver.Events.Count),
                i => store.DamageResolver.Events.Get(i).Type == GameplayEventType.AbilityActivated);
        }

        [Fact]
        public void Spend_ExactAmount_AppliedEqualsNegativeRequest()
        {
            var store = PlayerStore();
            store.PlayerMana[0] = 7f;
            var handle = store.GetEntityHandle(0);
            var result = store.ResourceResolver.TryApply(new ResourceRequest(handle, handle, new AttributeKey(7),
                7f, ResourceOperation.Spend, 0, 12L, ownerPlayerId: 0));
            Assert.True(result.Accepted);
            Assert.Equal(-7f, result.Applied);
            Assert.Equal(0f, store.PlayerMana[0]);
        }

        private static ComponentStore PlayerStore()
        {
            var store = new ComponentStore();
            store.GameplayPhaseContext = new PhaseContext(PhaseContextKind.Wave);
            store.AddPlayer(0, 10f, 1f, 1f, 1);
            store.PlayerMaxHealth[0] = 10f;
            store.PlayerCurrentHealth[0] = 10f;
            store.PlayerMaxMana[0] = 20f;
            store.PlayerMana[0] = 10f;
            return store;
        }

        private static ExecutionDefinition Execution(EffectPayloadKind payload, float magnitude,
            ExecutionOperation operation, int id = 0) =>
            new ExecutionDefinition(new ExecutionId(id), payload, magnitude, new TagId(0),
                operation: operation);

        private static GameplayCatalog Catalog(ExecutionDefinition execution, CostDefinition[]? costs = null)
        {
            var targeting = new TargetingDefinition(new TargetingId(0), TargetingShape.Single, 10, 1, 1, 1);
            var ability = new AbilityDefinition(new AbilityId(0), "typed", targeting, ClockId.Combat, 2f,
                GameplayPhaseMask.Wave, Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer,
                executions: new[] { execution.Id }, costs: costs ?? Array.Empty<CostDefinition>());
            return new GameplayCatalog(new[] { ability }, new[] { targeting }, Array.Empty<GameplayEffectDefinition>(),
                new[] { execution }, Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new Dictionary<string, AbilityId> { ["typed"] = ability.Id });
        }

        private static GameplayCatalog CatalogWithGrantedEffect(CostDefinition[]? costs = null)
        {
            var targeting = new TargetingDefinition(new TargetingId(0), TargetingShape.Single, 10, 1, 1, 1);
            var effect = DurationEffect(0);
            var execution = Execution(EffectPayloadKind.Damage, 5f, ExecutionOperation.ApplyDamage);
            var ability = new AbilityDefinition(new AbilityId(0), "typed", targeting, ClockId.Combat, 2f,
                GameplayPhaseMask.Wave, new[] { effect.Id }, Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer,
                executions: new[] { execution.Id }, costs: costs ?? Array.Empty<CostDefinition>());
            return new GameplayCatalog(new[] { ability }, new[] { targeting }, new[] { effect },
                new[] { execution }, Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new Dictionary<string, AbilityId> { ["typed"] = ability.Id });
        }

        private static AbilityActivationRequest Request(int targetId) =>
            new AbilityActivationRequest(0, 0, 0f, targetId, new AbilityId(0));

        private sealed class FailCommitHandler : IAbilityPayloadHandler
        {
            public bool Supports(ExecutionDefinition execution) => true;
            public bool CanCommit(AbilityPayloadContext context) => true;
            public int Commit(AbilityPayloadContext context, out AbilityActivationRejectReason rejectReason)
            {
                rejectReason = AbilityActivationRejectReason.UnsupportedDefinition;
                return -1;
            }
            public void ContributeCommitCapacity(AbilityPayloadContext context,
                ref int resourceRequests, ref int resourceEvents, ref int damageRequests, ref int damageEvents)
            { }
        }

        private sealed class SpendFailHandler : IAbilityPayloadHandler
        {
            public bool Supports(ExecutionDefinition execution) => true;
            public bool CanCommit(AbilityPayloadContext context) => true;
            public int Commit(AbilityPayloadContext context, out AbilityActivationRejectReason rejectReason)
            {
                var source = context.Source;
                var spend = new ResourceRequest(source, source, new AttributeKey(7), 1f,
                    ResourceOperation.Spend, 0, context.Store.AllocateGameplaySequence(source.Index),
                    context.Request.OwnerPlayerId);
                var result = context.Store.ResourceResolver.TryApply(spend);
                if (result.Accepted)
                {
                    rejectReason = AbilityActivationRejectReason.None;
                    return 1;
                }
                rejectReason = GameplayAbilityRuntime.MapResourceReject(result.Reason);
                return -1;
            }
            public void ContributeCommitCapacity(AbilityPayloadContext context,
                ref int resourceRequests, ref int resourceEvents, ref int damageRequests, ref int damageEvents)
            { }
        }

        private static GameplayCatalog TwoDamageAbilities(float costA, float costB)
        {
            var targeting = new TargetingDefinition(new TargetingId(0), TargetingShape.Single, 10, 1, 1, 1);
            var execA = Execution(EffectPayloadKind.Damage, 5f, ExecutionOperation.ApplyDamage, 0);
            var execB = Execution(EffectPayloadKind.Damage, 5f, ExecutionOperation.ApplyDamage, 1);
            var a = new AbilityDefinition(new AbilityId(0), "a", targeting, ClockId.Combat, 1f,
                GameplayPhaseMask.Wave, Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer,
                executions: new[] { execA.Id }, costs: new[] { new CostDefinition(new AttributeKey(7), costA) });
            var b = new AbilityDefinition(new AbilityId(1), "b", targeting, ClockId.Combat, 1f,
                GameplayPhaseMask.Wave, Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer,
                executions: new[] { execB.Id }, costs: new[] { new CostDefinition(new AttributeKey(7), costB) });
            return new GameplayCatalog(new[] { a, b }, new[] { targeting }, Array.Empty<GameplayEffectDefinition>(),
                new[] { execA, execB }, Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new Dictionary<string, AbilityId> { ["a"] = a.Id, ["b"] = b.Id });
        }

        private static GameplayEffectDefinition DurationEffect(int id, ModifierDefinition[]? modifiers = null) =>
            new GameplayEffectDefinition(new EffectId(id), EffectType.Duration,
                modifiers ?? Array.Empty<ModifierDefinition>(),
                3f, 0f, ClockId.Combat, StackingBehavior.None, 1, RefreshPolicy.None, SourceDeathPolicy.Persist,
                EffectPayloadKind.GameplayEvent, new TagId(id), Array.Empty<ExecutionId>());

        private static GameplayCatalog TwoDurationAbilities(ModifierDefinition? extra = null)
        {
            var targeting = new TargetingDefinition(new TargetingId(0), TargetingShape.Single, 1, 1, 1, 1);
            var mods = extra.HasValue ? new[] { extra.Value } : Array.Empty<ModifierDefinition>();
            var e0 = DurationEffect(0, mods.Length == 0 ? null : mods);
            var e1 = DurationEffect(1, mods.Length == 0 ? null : mods);
            var a = new AbilityDefinition(new AbilityId(0), "e0", targeting, ClockId.Combat, 1f,
                GameplayPhaseMask.Wave, new[] { e0.Id }, Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer);
            var b = new AbilityDefinition(new AbilityId(1), "e1", targeting, ClockId.Combat, 1f,
                GameplayPhaseMask.Wave, new[] { e1.Id }, Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer);
            return new GameplayCatalog(new[] { a, b }, new[] { targeting }, new[] { e0, e1 },
                Array.Empty<ExecutionDefinition>(), Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new Dictionary<string, AbilityId> { ["e0"] = a.Id, ["e1"] = b.Id });
        }
    }
}
