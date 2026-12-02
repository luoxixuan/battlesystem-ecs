using System;
using System.Collections.Generic;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayTagHierarchyTests
    {
        [Fact]
        public void GrantingStunIncrementsControlAndDebuffCounts()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 10f, 1f, 1f, 1);
            int target = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            var grant = LeafGrant(20, CatalogRegistries.StunTag, CatalogRegistries.StunTag);

            Assert.True(store.GameplayEffectsRuntime.TryApply(grant.Id, grant,
                store.GetEntityHandle(0), store.GetEntityHandle(target), out _));

            Assert.True(GameplayTagRuntime.HasTag(store, target, CatalogRegistries.StunTag));
            Assert.True(GameplayTagRuntime.HasTag(store, target, CatalogRegistries.ControlTag));
            Assert.True(GameplayTagRuntime.HasTag(store, target, CatalogRegistries.DebuffTag));
            Assert.Equal(1, store.TagState.GetCount(target, CatalogRegistries.StunTag));
            Assert.Equal(1, store.TagState.GetCount(target, CatalogRegistries.ControlTag));
            Assert.Equal(1, store.TagState.GetCount(target, CatalogRegistries.DebuffTag));
            Assert.False(GameplayTagRuntime.HasTag(store, target, CatalogRegistries.TowerSilencedTag));
        }

        [Fact]
        public void RequiredControlTagIsSatisfiedByGrantedStun()
        {
            var store = WaveStore();
            store.AddPlayer(0, 10f, 1f, 1f, 1);
            store.PlayerMaxMana[0] = 10f;
            var targeting = new TargetingDefinition(new TargetingId(0), TargetingShape.Shield, 0, 1, 1, 1,
                relation: RelationFilter.Self, maxTargetsMode: MaxTargetsPolicy.Fixed);
            var execution = new ExecutionDefinition(new ExecutionId(0), EffectPayloadKind.Shield, 2f, new TagId(0),
                operation: ExecutionOperation.ApplyShield);
            var ability = new AbilityDefinition(new AbilityId(0), "needs-control", targeting, ClockId.Combat, 2f,
                GameplayPhaseMask.Wave, Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer,
                executions: new[] { execution.Id }, requiredTags: new[] { CatalogRegistries.ControlTag });
            var catalog = new GameplayCatalog(new[] { ability }, new[] { targeting }, Array.Empty<GameplayEffectDefinition>(),
                new[] { execution }, Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new Dictionary<string, AbilityId>());
            var timers = new float[1];
            var missing = GameplayAbilityRuntime.Activate(store, catalog, timers, new AbilityActivationRequest(0, 0, 0f, 0, ability.Id));
            Assert.Equal(AbilityActivationRejectReason.TagRequirementsNotMet, missing.Reason);

            var grant = LeafGrant(25, CatalogRegistries.StunTag, CatalogRegistries.StunTag);
            Assert.True(store.GameplayEffectsRuntime.TryApply(grant.Id, grant,
                store.GetEntityHandle(0), store.GetEntityHandle(0), out _));
            var accepted = GameplayAbilityRuntime.Activate(store, catalog, timers, new AbilityActivationRequest(0, 0, 0f, 0, ability.Id));
            Assert.True(accepted.Accepted, accepted.Reason.ToString());
        }

        private static ComponentStore WaveStore()
        {
            var store = new ComponentStore();
            store.GameplayPhaseContext = new PhaseContext(PhaseContextKind.Wave);
            return store;
        }

        private static GameplayEffectDefinition LeafGrant(int id, TagId leaf, TagId stackKey) =>
            new GameplayEffectDefinition(new EffectId(id), EffectType.Duration,
                Array.Empty<ModifierDefinition>(), 5f, 0f, ClockId.Combat, StackingBehavior.None, 1,
                RefreshPolicy.None, SourceDeathPolicy.Persist, EffectPayloadKind.GameplayEvent,
                leaf, Array.Empty<ExecutionId>(), grantedTags: new[] { leaf }, stackKey: stackKey);
    }
}
