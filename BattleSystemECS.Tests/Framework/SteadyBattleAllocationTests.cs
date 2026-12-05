#nullable enable
using System;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class SteadyBattleAllocationTests
    {
        [Fact]
        public void ReusableReservationSurvivesAbandonAndPublishesOnlyCurrentBatch()
        {
            var damage = new GameplayEventQueue(4, 0);
            var resource = new GameplayEventQueue(4, 0);
            var owned = new GameplayEventQueue.GameplayEventReservation(1, 1);
            var old = new GameplayEvent(GameplayEventType.AbilityRejected, default, default, 17);
            var next = new GameplayEvent(GameplayEventType.AbilityRejected, default, default, 29);

            using (var lease = GameplayEventQueue.TryReserveAtomic(damage, 1, resource, 1, owned))
            {
                Assert.Same(owned, lease);
                lease.StageFirst(old);
            }
            Assert.Equal(0, damage.Count);
            Assert.Equal(0, resource.Count);

            using (var lease = GameplayEventQueue.TryReserveAtomic(damage, 1, resource, 1, owned))
            {
                lease.StageFirst(next);
                lease.StageSecond(next);
                lease.Commit();
            }
            Assert.Equal(1, damage.Count);
            Assert.Equal(1, resource.Count);
            Assert.Equal(next, damage.Get(0));
            Assert.Equal(next, resource.Get(0));
        }

        [Fact]
        public void SynergyTypeBucketsReuseWorkingStorageAndClearMissingGroups()
        {
            using var store = new ComponentStore();
            var system = new TowerSynergySystem(store, new MockRenderer());
            var a = store.CreateEntity();
            var b = store.CreateEntity();
            var c = store.CreateEntity();
            store.AddTower(a, TowerType.Tesla, 1f, 2, 1f, 1, 0f);
            store.AddTower(b, TowerType.Tesla, 1f, 2, 1f, 1, 0f);
            store.AddTower(c, TowerType.Tesla, 1f, 2, 1f, 1, 0f);
            system.SetTurn();
            system.Update();
            int oldTier = store.TowerSynergyTier[a];
            Assert.True(oldTier > 0);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int tick = 0; tick < 100; tick++)
            {
                system.SetTurn();
                system.Update();
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(before, after);
            store.DestroyEntity(b);
            system.SetTurn();
            system.Update();
            Assert.Equal(0, store.TowerSynergyTier[a]);
        }

        [Theory]
        [InlineData("charge_attack_2", EnemyActionType.ChargeAttack)]
        [InlineData("enemy_cast_heal", EnemyActionType.HealAllies)]
        [InlineData("charge_attack_foo", EnemyActionType.None)]
        [InlineData("charge_attack_", EnemyActionType.None)]
        [InlineData(null, EnemyActionType.None)]
        public void ActionParsingPreservesSuffixRules(string? action, EnemyActionType expected)
        {
            Assert.Equal(expected, EnemyAISystem.StringToActionEnum(action));
        }
    }
}
