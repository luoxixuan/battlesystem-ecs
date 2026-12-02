using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Integration
{
    public sealed class GameplayCatalogProductionFlowTests : BattleTestBase
    {
        [Fact]
        public void CompiledComboEffectChangesTowerAttackAfterProductionTick()
        {
            int playerId = Player(p =>
            {
                p.X = 0f;
                p.Y = 0f;
                p.AttackDamage = 1f;
                p.AttackRange = 1f;
                p.AttackSpeed = 0.01f;
            });
            int enemyId = Enemy(e =>
            {
                e.X = 5f;
                e.Y = 1f;
                e.Health = 5000f;
                e.MaxHealth = 5000f;
                e.Damage = 0f;
                e.MoveSpeed = 0f;
            });
            float towerBaseDamage = 40f;
            float bonus = 0.25f;
            int towerId = RawTower(5, 1, BattleSystemECS.Components.TowerType.Basic,
                damage: towerBaseDamage, range: 3, speed: 1f);
            Store.TowerCritChance[towerId] = 0f;
            Store.TowerDamageVariance[towerId] = 0f;

            var config = GameConfigLoader.LoadStrictCatalog(Renderer);
            config.Combo.TriggerThreshold = 1;
            config.Combo.ComboDamageBonusPerKill = bonus;
            config.Combo.ComboMaxMultiplier = 3f;
            var stateMachine = new StateMachine();
            var registry = new SystemRegistry();
            registry.CreateAll(Store, config, Renderer, playerId, stateMachine);
            registry.WireDependencies(Store, playerId);
            var scheduler = new FrameScheduler(Store, config);
            registry.AssignToGroups(scheduler);
            scheduler.Phase = GameState.WavePhase;
            Store.RebuildSpatialGrid();

            var comboEffect = config.CompiledCatalog!.Effects[config.CompiledCatalog.Effects.Count - 1];
            float firstBefore = Store.EnemyHealth[enemyId];
            scheduler.Tick(1f, 0);
            float firstDamage = firstBefore - Store.EnemyHealth[enemyId];
            Assert.True(firstDamage > 0f, "tower must land at least one hit in the first production tick");

            bool comboOnTower = false;
            for (int slot = 0; slot < Store.GetEffectCount(towerId); slot++)
            {
                if (!Store.TryGetActiveEffectAt(towerId, slot, out _, out var appliedDefinition, out _)) continue;
                if (appliedDefinition.Id != comboEffect.Id) continue;
                comboOnTower = true;
            }
            Assert.True(comboOnTower, "HitConfirmed combo must attach to the attacking tower source");

            float baseDamage = Store.TowerAttackDamage[towerId];
            float expected = baseDamage * (1f + bonus);
            float boosted = Store.GetTowerAttackDamage(towerId);
            Assert.Equal(expected, boosted, 3);
            Assert.True(boosted > baseDamage);

            Store.EnemyInvulnFramesLeft[enemyId] = 0;
            Store.EnemyBlinkIFramesLeft[enemyId] = 0f;
            Store.TowerLastAttackTime[towerId] = Store.TowerAttackSpeed[towerId] > 0f
                ? 1f / Store.TowerAttackSpeed[towerId]
                : 1f;
            float secondBefore = Store.EnemyHealth[enemyId];
            scheduler.Tick(1f, 1);
            float secondDamage = secondBefore - Store.EnemyHealth[enemyId];
            Assert.True(secondDamage >= boosted * 0.9f,
                $"boosted tower projection must drive subsequent damage (boosted={boosted}, second={secondDamage})");
        }
    }
}
