using System;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class TailAllocationCleanupTests
    {
        private sealed class ToggleLogger : MockRenderer, IRenderer
        {
            public bool IsLogEnabled { get; set; }
        }

        private static int Enemy(ComponentStore store) =>
            store.AddEnemyWithType(2, 3, 1f, 50f, 50f, 1f, 1, 1, "Normal");

        [Fact]
        public void FullCorpsePoolOnlyFormatsForAnEnabledReceiver()
        {
            using var store = new ComponentStore();
            var logger = new ToggleLogger();
            var system = new NecromancerSystem(store, new BattleSystemECS.Config.GameConfig(), logger);
            int id = Enemy(store);
            for (int i = 0; i < ComponentStore.MAX_CORPSE_QUEUE; i++)
                Assert.True(store.NecromancerQueueCorpse(id, 2, 3, "Normal", 1f, 0f) >= 0);

            system.QueueCorpse(id, 1f);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 128; i++) system.QueueCorpse(id, 1f);
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(before, after);
            Assert.Empty(logger.Logs);

            logger.IsLogEnabled = true;
            system.QueueCorpse(id, 1f);
            Assert.Contains($"enemy {id}", Assert.Single(logger.Logs));
        }

        [Fact]
        public void HitShieldReusesSnapshotAndIgnoresEnemiesAddedAfterSetTurn()
        {
            using var store = new ComponentStore();
            var system = new HitShieldSystem(store);
            int first = Enemy(store);
            system.SetTurn(1);
            int late = Enemy(store);
            foreach (int id in new[] { first, late })
            {
                store.EnemyHitShieldMax[id] = 2;
                store.EnemyHitShieldRegenInterval[id] = 1;
                store.EnemyHitShieldTimer[id] = 1;
            }

            system.Update(1);
            Assert.Equal(1f, store.EnemyHitShieldCount[first]);
            Assert.Equal(0f, store.EnemyHitShieldCount[late]);
            system.SetTurn(2);
            system.Update(1);
            Assert.Equal(1f, store.EnemyHitShieldCount[late]);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i=0; i<128; i++) system.SetTurn(3+i);
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(before, after);
        }

        [Fact]
        public void ExhaustedTrapDoesNotSkipTheNextTowerAfterSwapRemove()
        {
            using var store = new ComponentStore();
            var system = new DeployableTrapSystem(store);
            int first = AddTrap(store, 2, 3);
            int second = AddTrap(store, 2, 4);
            int last = AddTrap(store, 2, 5);
            int enemy = Enemy(store);

            system.Update();

            Assert.Empty(store.ActiveTowerIds);
            Assert.False(store.TowerActive[first]);
            Assert.False(store.TowerActive[second]);
            Assert.False(store.TowerActive[last]);
            Assert.True(store.EnemyStunFlag[enemy]);
        }

        private static int AddTrap(ComponentStore store, int x, int y)
        {
            int id = store.CreateEntity();
            store.AddTower(id, TowerType.Basic, 1f, 3, 1f, 1, 1f);
            store.PositionX[id] = x;
            store.PositionY[id] = y;
            store.TowerIsTrap[id] = true;
            store.TowerTrapCharges[id] = 1;
            store.TowerTrapTriggerRadius[id] = 4;
            store.TowerTrapEffectType[id] = 1;
            store.TowerTrapEffectValue[id] = 1;
            return id;
        }
    }
}
