using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Components;
using Xunit;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayAbilityRuntimeTests
    {
        [Fact]
        public void CatalogActivationCommitsDamageAndPublishesAbilityEvent()
        {
            var store = WaveStore();
            store.AddPlayer(0, 20f, 1f, 1f, 1);
            int enemy = store.AddEnemy(0, 0, 1, 10f, 10f, 1, 1, 1);
            var targeting = new TargetingDefinition(new TargetingId(0), TargetingShape.Single, 10, 1, 1, 1);
            var execution = new ExecutionDefinition(new ExecutionId(0), EffectPayloadKind.Damage, 3f, new TagId(0));
            var ability = new AbilityDefinition(new AbilityId(0), "typed", targeting, ClockId.Combat, 2f,
                GameplayPhaseMask.Wave, Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer, executions: new[] { execution.Id });
            var catalog = new GameplayCatalog(new[] { ability }, new[] { targeting }, Array.Empty<GameplayEffectDefinition>(),
                new[] { execution }, Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new System.Collections.Generic.Dictionary<string, AbilityId> { ["typed"] = ability.Id });
            var timers = new float[1];
            var result = GameplayAbilityRuntime.Activate(store, catalog, timers,
                new AbilityActivationRequest(0, 0, 0f, enemy, ability: ability.Id));
            Assert.True(result.Accepted, result.Reason.ToString());
            Assert.Equal(1, result.AppliedEffects);
            Assert.Equal(2f, timers[0]);
            bool published = false;
            for (int i = 0; i < store.DamageResolver.Events.Count; i++)
                if (store.DamageResolver.Events.Get(i).Type == GameplayEventType.AbilityActivated) published = true;
            Assert.True(published);
            Assert.True(store.AbilityRequests.PeakCount >= 1);
            Assert.Equal(0, store.AbilityRequests.Count);
        }

        [Fact]
        public void CatalogActivationRejectsInsufficientCostWithoutPartialState()
        {
            var store = PlayerStore();
            store.PlayerMana[0] = 2f;
            var timers = new float[1];
            var catalog = Catalog(Execution(EffectPayloadKind.Shield, 2f, ExecutionOperation.ApplyShield),
                costs: new[] { new CostDefinition(new AttributeKey(7), 3f) });
            var result = GameplayAbilityRuntime.Activate(store, catalog, timers, Request(0));
            Assert.False(result.Accepted);
            Assert.Equal(AbilityActivationRejectReason.Cost, result.Reason);
            Assert.Equal(2f, store.PlayerMana[0]);
            Assert.Equal(0f, store.PlayerShield[0]);
            Assert.Equal(0f, timers[0]);
        }

        [Fact]
        public void MultiTargetHealCommitsCostEventAndCooldownOnceAndRejectsSecondSameFrame()
        {
            var store = PlayerStore();
            store.PlayerMana[0] = 5f;
            int first = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            int second = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            store.EnemyHealth[first] = 3f;
            store.EnemyHealth[second] = 4f;
            store.ResourceResolver.EnableDeferred(true);
            var catalog = Catalog(Execution(EffectPayloadKind.Heal, 1f, ExecutionOperation.ApplyHeal),
                costs: new[] { new CostDefinition(new AttributeKey(7), 1f) });
            var cooldowns = new float[1];
            var request = Request(first);
            var targets = new[] { first, second };
            var magnitudes = new[] { 2f, 3f };

            var accepted = GameplayAbilityRuntime.ActivateHealTargets(store, catalog, cooldowns, request, targets, magnitudes);
            int pending = store.ResourceResolver.PendingRequestCount;
            int events = store.DamageResolver.Events.Count;
            var rejected = GameplayAbilityRuntime.ActivateHealTargets(store, catalog, cooldowns, request, targets, magnitudes);

            Assert.True(accepted.Accepted);
            Assert.Equal(targets.Length, accepted.AppliedEffects);
            Assert.Equal(2, pending);
            Assert.Equal(4f, store.PlayerMana[0]);
            Assert.Equal(1, events);
            Assert.Equal(2f, cooldowns[0]);
            Assert.False(rejected.Accepted);
            Assert.Equal(AbilityActivationRejectReason.Cooldown, rejected.Reason);
            Assert.Equal(pending, store.ResourceResolver.PendingRequestCount);
            Assert.Equal(events, store.DamageResolver.Events.Count);
        }

        [Fact]
        public void ShieldDurationUsesCombatClockAndPublishesExpirationEvent()
        {
            var store = PlayerStore();
            const float configuredDuration = 5f;
            var execution = Execution(EffectPayloadKind.Shield, 3f, ExecutionOperation.ApplyShield,
                duration: configuredDuration);
            var result = Activate(store, Catalog(execution), 0);

            Assert.True(result.Accepted);
            Assert.Equal(3f, store.PlayerShield[0]);
            Assert.Equal(configuredDuration, store.PlayerShieldDuration[0]);
            Assert.Equal(GameplayEventType.ShieldChanged, store.ResourceResolver.Events.Get(0).Type);
            store.GameplayEffectsRuntime.Tick(configuredDuration, ClockId.Enemy);
            Assert.Equal(configuredDuration, store.PlayerShieldDuration[0]);
            store.GameplayEffectsRuntime.Tick(configuredDuration - 1f, ClockId.Combat);
            Assert.Equal(3f, store.PlayerShield[0]);
            store.GameplayEffectsRuntime.Tick(1f, ClockId.Combat);
            Assert.Equal(0f, store.PlayerShield[0]);
            Assert.Equal(0f, store.PlayerShieldDuration[0]);
            Assert.Equal(2, store.ResourceResolver.Events.Count);
            Assert.Equal(GameplayEventType.ShieldChanged, store.ResourceResolver.Events.Get(1).Type);
        }

        [Fact]
        public void MultiHitAbilityTreatsLaterHitAfterLethalCommitAsSuccessfulNoOp()
        {
            var store = PlayerStore();
            int enemy = store.AddEnemy(0, 0, 1f, 3f, 3f, 1f, 1, 1);
            var executions = new[]
            {
                Execution(EffectPayloadKind.Damage, 4f, ExecutionOperation.ApplyDamage, id: 0),
                Execution(EffectPayloadKind.Damage, 5f, ExecutionOperation.ApplyDamage, id: 1)
            };
            var cooldowns = new float[1];

            var result = GameplayAbilityRuntime.Activate(store, Catalog(executions), cooldowns, Request(enemy));

            Assert.True(result.Accepted,
                $"activation={result.Reason}, damage={store.DamageResolver.LastRejection}");
            Assert.Equal(0f, store.EnemyHealth[enemy]);
            Assert.True(store.IsEnemyPendingDeath(enemy));
            Assert.Equal(2f, cooldowns[0]);
            Assert.Contains(Enumerable.Range(0, store.DamageResolver.Events.Count),
                i => store.DamageResolver.Events.Get(i).Type == GameplayEventType.AbilityActivated);
        }

        private static void AssertEventTypesEqual(GameplayEventQueue expected, GameplayEventQueue actual)
        {
            Assert.Equal(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; i++) Assert.Equal(expected.Get(i).Type, actual.Get(i).Type);
        }

        private static GameplayEffectDefinition DurationEffect(int id, ModifierDefinition[]? modifiers = null) =>
            new GameplayEffectDefinition(new EffectId(id), EffectType.Duration, modifiers ?? Array.Empty<ModifierDefinition>(),
                3f, 0f, ClockId.Combat, StackingBehavior.None, 1, RefreshPolicy.None, SourceDeathPolicy.Persist,
                EffectPayloadKind.GameplayEvent, new TagId(id), Array.Empty<ExecutionId>());

        private static ComponentStore WaveStore()
        {
            var store = new ComponentStore();
            store.GameplayPhaseContext = new PhaseContext(PhaseContextKind.Wave);
            return store;
        }

        private static ComponentStore PlayerStore()
        {
            var store = WaveStore();
            store.AddPlayer(0, 10f, 1f, 1f, 1);
            store.PlayerMaxHealth[0] = 10f;
            store.PlayerMaxMana[0] = 10f;
            return store;
        }

        private static ExecutionDefinition Execution(EffectPayloadKind payload, float magnitude,
            ExecutionOperation operation, float duration = 0f, int id = 0) =>
            new ExecutionDefinition(new ExecutionId(id), payload, magnitude, new TagId(0),
                duration: duration, operation: operation);

        private static GameplayCatalog Catalog(ExecutionDefinition execution, TargetingShape shape = TargetingShape.Single,
            CostDefinition[]? costs = null) => Catalog(new[] { execution }, costs, shape);

        private static GameplayCatalog Catalog(ExecutionDefinition[] executions, CostDefinition[]? costs = null,
            TargetingShape shape = TargetingShape.Single)
        {
            var targeting = new TargetingDefinition(new TargetingId(0), shape, 10, 1, 1, 1, radius: 10f);
            var ids = new ExecutionId[executions.Length];
            for (int i = 0; i < ids.Length; i++) ids[i] = executions[i].Id;
            var ability = new AbilityDefinition(new AbilityId(0), "typed", targeting, ClockId.Combat, 2f,
                GameplayPhaseMask.Wave, Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer, executions: ids,
                costs: costs ?? Array.Empty<CostDefinition>());
            return new GameplayCatalog(new[] { ability }, new[] { targeting }, Array.Empty<GameplayEffectDefinition>(),
                executions, Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new System.Collections.Generic.Dictionary<string, AbilityId> { ["typed"] = ability.Id });
        }

        private static AbilityActivationRequest Request(int targetId) =>
            new AbilityActivationRequest(0, 0, 0f, targetId, new AbilityId(0));

        private static AbilityActivationResult Activate(ComponentStore store, GameplayCatalog catalog, int targetId) =>
            GameplayAbilityRuntime.Activate(store, catalog, new float[1], Request(targetId));

        private sealed class RecordingPayloadHandler : IAbilityPayloadHandler
        {
            private readonly EffectPayloadKind _supported;
            public int CommitCount { get; private set; }
            public EffectPayloadKind LastPayload { get; private set; }
            public RecordingPayloadHandler(EffectPayloadKind supported) { _supported = supported; }
            public bool Supports(ExecutionDefinition execution) => execution.Payload == _supported;
            public bool CanCommit(AbilityPayloadContext context) => context.Execution.Payload == _supported;
            public int Commit(AbilityPayloadContext context, out AbilityActivationRejectReason rejectReason)
            {
                rejectReason = AbilityActivationRejectReason.None;
                CommitCount++;
                LastPayload = context.Execution.Payload;
                return 1;
            }
            public void ContributeCommitCapacity(AbilityPayloadContext context,
                ref int resourceRequests, ref int resourceEvents, ref int damageRequests, ref int damageEvents)
            { }
        }
    }
}
