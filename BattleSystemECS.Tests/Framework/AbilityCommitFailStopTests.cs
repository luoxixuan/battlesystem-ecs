using System;
using System.Collections.Generic;
using System.Reflection;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Content.Contracts;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>
    /// P2 / F12：预校验通过后的运行时竞争改为拒绝事实，不再 throw prevalidated/during commit。
    /// </summary>
    public sealed class AbilityCommitFailStopTests : BattleTestBase
    {
        [Fact]
        public void PlayerDamagePublishFailure_CancelsWithoutThrow_HealthUnchanged()
        {
            int player = Player(p => { p.Health = 80f; });
            Store.GameplayPhaseContext = new PhaseContext(PhaseContextKind.Wave);
            Store.PlayerMaxHealth[player] = 80f;
            int enemy = Enemy(e => { e.X = 0f; e.Y = 0f; e.Damage = 10f; });
            var catalog = DamageToPlayerCatalog();
            var handler = new EnemyAbilitySystem(Store, Renderer, player, new GameConfig { CompiledCatalog = catalog });
            Store.DeferAbilityAndEffectCommit = true;
            var request = new AbilityActivationRequest(enemy, 0, 0f, player, new AbilityId(0),
                magnitudeOverride: 5f, ownerPlayerId: player);
            Assert.True(GameplayAbilityRuntime.Activate(Store, catalog, new float[1], request, handler).Accepted);
            FillEventQueue(Store.ResourceResolver.Events);
            float health = Store.PlayerCurrentHealth[player];

            AbilityActivationResult committed = default;
            Exception? thrown = Record.Exception(() =>
                committed = GameplayAbilityRuntime.CommitQueuedAbilities(Store));

            Assert.Null(thrown);
            Assert.False(committed.Accepted);
            Assert.Equal(AbilityActivationRejectReason.QueueOverflow, committed.Reason);
            Assert.Equal(health, Store.PlayerCurrentHealth[player]);
            Assert.DoesNotContain("prevalidated", thrown?.Message ?? string.Empty, StringComparison.Ordinal);
        }

        private static GameplayCatalog DamageToPlayerCatalog()
        {
            var targeting = new TargetingDefinition(new TargetingId(0), TargetingShape.Single, 10, 1, 1, 1);
            var execution = new ExecutionDefinition(new ExecutionId(0), EffectPayloadKind.Damage, 5f, new TagId(0),
                operation: ExecutionOperation.ApplyDamage);
            var ability = new AbilityDefinition(new AbilityId(0), "hit", targeting, ClockId.Combat, 1f,
                GameplayPhaseMask.Wave, Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer, executions: new[] { execution.Id });
            return new GameplayCatalog(new[] { ability }, new[] { targeting }, Array.Empty<GameplayEffectDefinition>(),
                new[] { execution }, Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new Dictionary<string, AbilityId> { ["hit"] = ability.Id });
        }

        private static GameplayCatalog RestoreCatalog()
        {
            var targeting = new TargetingDefinition(new TargetingId(0), TargetingShape.TimeRewind, 10, 1, 1, 1);
            var execution = new ExecutionDefinition(new ExecutionId(0), EffectPayloadKind.Resource, 3f, new TagId(0),
                operation: ExecutionOperation.RestoreSnapshot);
            var ability = new AbilityDefinition(new AbilityId(0), "rewind", targeting, ClockId.Combat, 1f,
                GameplayPhaseMask.Wave, Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(),
                CatalogRegistries.SkillExecutor, CatalogRegistries.SkillConsumer, executions: new[] { execution.Id });
            return new GameplayCatalog(new[] { ability }, new[] { targeting }, Array.Empty<GameplayEffectDefinition>(),
                new[] { execution }, Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(),
                new Dictionary<string, AbilityId> { ["rewind"] = ability.Id });
        }

        private static GameConfig EnemyConfig(EnemyAbilityDef ability)
        {
            var config = new GameConfig
            {
                StrictCatalogReferences = true,
                EnemyAbilities = new List<EnemyAbilityDef> { ability }
            };
            config.CompiledCatalog = CatalogCompiler.CompileEnemyExtensions(CatalogCompiler.CreateEmpty(),
                config.EnemyAbilities);
            return config;
        }

        private static void FillEventQueue(GameplayEventQueue queue)
        {
            var filler = new GameplayEvent(GameplayEventType.HitConfirmed, default, default, 1L);
            while (queue.TryPublish(filler, true)) { }
            Assert.False(queue.CanPublish(1, true));
        }

        private void ExhaustEntityPool()
        {
            typeof(ComponentStore).GetField("nextEntityId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(Store, ComponentStore.MAX_ENTITIES);
        }

        private void LeaveEntitySlots(int slots)
        {
            typeof(ComponentStore).GetField("nextEntityId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(Store, ComponentStore.MAX_ENTITIES - slots);
        }

        private static int CountActiveTelegraphs(TelegraphSystem telegraph)
        {
            FieldInfo field = typeof(TelegraphSystem).GetField("_activeZoneIds",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            return ((System.Collections.IList)field.GetValue(telegraph)!).Count;
        }

        private sealed class StubRestore : ISnapshotRestorePort
        {
            public int Samples;
            public float RestoreResult = 1f;
            public int GetSampleCount(int playerId) => Samples;
            public float RestoreFromSnapshot(int playerId, float secondsBack) =>
                RestoreFromSnapshot(playerId, playerId, secondsBack);
            public float RestoreFromSnapshot(int sourceEntityId, int playerId, float secondsBack) => RestoreResult;
        }

        private sealed class StubResurrect : IResurrectionPort
        {
            public void SetTurn(int turn, float simTime) { }
            public bool CanMassResurrect(float centerX, float centerY, float radius) => false;
            public int MassResurrect(int playerId, float centerX, float centerY, float radius, float hpFraction) => 0;
        }
    }
}
