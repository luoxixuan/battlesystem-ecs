using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Components;
using System;
using System.Linq;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class ResourceLifecycleAtomicityTests
    {
        private static ComponentStore StoreWithFullResourceQueue()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 100f, 1f, 1f, 1);
            var filler = new GameplayEvent(GameplayEventType.AbilityRejected, default(EntityHandle), default(EntityHandle), 9001L);
            while (store.ResourceResolver.Events.TryPublish(filler, true)) { }
            return store;
        }

        [Fact]
        public void ShieldBatchPublicationFailureRollsBackState()
        {
            using (var store = new ComponentStore())
            {
                store.AddPlayer(0, 100f, 1f, 1f, 1);
                var handle = store.GetEntityHandle(0);
                float before = store.PlayerShield[0];
                store.ResourceResolver.Events.BeforeBatchPublish = () =>
                {
                    store.ResourceResolver.Events.BeforeBatchPublish = null;
                    while (store.ResourceResolver.Events.TryPublish(new GameplayEvent(GameplayEventType.AbilityRejected, handle, handle, 99L), true)) { }
                };
                var result = store.ResourceResolver.TryApply(new ShieldRequest(handle, handle, 5f, 2f, ClockId.Combat, 1L), 0);
                Assert.False(result.Accepted);
                Assert.Equal(ResourceRejectionReason.RequestQueueOverflow, result.Reason);
                Assert.Equal(before, store.PlayerShield[0]);
            }
        }

        [Fact]
        public void DamagePublicationFailureRollsBackBeforeSuccessfulLethalRetry()
        {
            using var store = new ComponentStore();
            store.AddPlayer(0, 100f, 1f, 1f, 1);
            int enemy = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            var source = store.GetEntityHandle(0);
            var target = store.GetEntityHandle(enemy);
            store.BindOwnerThread();

            int observerCalls = 0;
            store.DamageResolver.EventObserver = _ => observerCalls++;
            var events = store.DamageResolver.Events;
            events.BeforeBatchPublish = () =>
            {
                events.BeforeBatchPublish = null;
                // Fail after applying damage, not at initial request validation.
                Assert.Equal(0f, store.EnemyHealth[enemy]);
                var filler = new GameplayEvent(GameplayEventType.AbilityRejected, source, target, 9001L);
                while (events.TryPublish(filler, true)) { }
            };

            var failed = store.DamageResolver.TryApply(new DamageRequest(source, target, 10f, DamageType.True, 42L, ownerPlayerId: 0));
            Assert.False(failed.Accepted);
            Assert.Equal(DamageRejectionReason.RequestQueueOverflow, failed.Reason);
            Assert.Equal(10f, store.EnemyHealth[enemy]);
            Assert.False(store.IsEnemyPendingDeath(enemy));
            Assert.Equal(0, store.DeathEnqueueCount);
            Assert.Equal(0, observerCalls);

            events.Clear();
            var success = store.DamageResolver.TryApply(new DamageRequest(source, target, 10f, DamageType.True, 41L, ownerPlayerId: 0));
            Assert.True(success.Accepted);
            Assert.True(success.DeathQueued);
            Assert.Equal(0f, store.EnemyHealth[enemy]);
            Assert.True(store.IsEnemyPendingDeath(enemy));
            Assert.Equal(1, store.DeathEnqueueCount);
            Assert.Equal(1, observerCalls);
            Assert.Single(Enumerable.Range(0, events.Count), i => events.Get(i).Type == GameplayEventType.DeathQueued);
        }

        [Fact]
        public void DeathBatchCommitsAtExactReservedCapacity()
        {
            using (var store = new ComponentStore())
            {
                store.AddPlayer(0, 100f, 1f, 1f, 1);
                int first = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
                int second = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
                store.EnemyGoldReward[first] = store.EnemyGoldReward[second] = 1;
                var filler = new GameplayEvent(GameplayEventType.AbilityRejected, default(EntityHandle), default(EntityHandle), 9001L);
                for (int i = 0; i < store.DamageResolver.Events.Capacity - 2; i++) Assert.True(store.DamageResolver.Events.TryPublish(filler, true));
                for (int i = 0; i < store.ResourceResolver.Events.Capacity - 2; i++) Assert.True(store.ResourceResolver.Events.TryPublish(filler, true));
                store.QueueEnemyDeath(first, 0, 101L, store.GetEntityHandle(0));
                store.QueueEnemyDeath(second, 0, 102L, store.GetEntityHandle(0));

                store.ResolveEnemiesKilledThisFrame();

                Assert.Equal(2, store.TotalKills);
                Assert.Equal(store.DamageResolver.Events.Capacity, store.DamageResolver.Events.Count);
                Assert.Equal(store.ResourceResolver.Events.Capacity, store.ResourceResolver.Events.Count);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DeathRewardsKeepFactOrderingClampsAndAllowOwnerThreadCallbackReentry(bool queue101Before102)
        {
            using var store = new ComponentStore { WaveGoldDecayRate = 0f };
            const int player = 0;
            store.AddPlayer(player, 100f, 1f, 1f, 1);
            var source = store.GetEntityHandle(player);
            store.PlayerGold[player] = 0f;
            store.PlayerMana[player] = 9f;
            store.PlayerMaxMana[player] = 10f;

            int first = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 5, 1);
            int second = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 3, 1);
            store.EnemyMarked[first] = true;
            store.EnemyMarkedDamageBonus[first] = -2f; // +5 then -10 clamps to zero, before +7 execute.
            store.EnemyExecuteThreshold[first] = 0.5f;
            store.EnemyExecuteBonusGold[first] = 7f;
            store.EnemyExecuteBonusMana[first] = 8f;
            if (queue101Before102)
            {
                store.QueueEnemyDeath(first, player, 101L, source);
                store.QueueEnemyDeath(second, player, 102L, source);
            }
            else
            {
                store.QueueEnemyDeath(second, player, 102L, source);
                store.QueueEnemyDeath(first, player, 101L, source);
            }

            // The current same-producer bag drains in reverse enqueue order.
            float expectedBaseGold = queue101Before102 ? 7f : 10f;
            int callbackCount = 0;
            store.BindOwnerThread();
            store.OnEnemyKilled += (enemy, _) =>
            {
                callbackCount++;
                Assert.Equal(10f, store.PlayerMana[player]);
                Assert.Equal(0, store.DamageResolver.Events.Count);
                if (enemy != first) return;

                Assert.Equal(expectedBaseGold, store.PlayerGold[player]);
                Assert.Equal(0, store.ResourceResolver.Events.Count);
                Assert.Equal(2f, store.ResourceResolver.ApplyLifecycleGold(player, 2f, source, 200L, player));
            };

            store.ResolveEnemiesKilledThisFrame();

            Assert.Equal(2, callbackCount);
            Assert.Equal(expectedBaseGold + 2f, store.PlayerGold[player]);
            Assert.Equal(10f, store.PlayerMana[player]);
            Assert.Equal(queue101Before102 ? new long[] { 102, 101 } : new long[] { 101, 102 }, Enumerable.Range(0, store.DamageResolver.Events.Count)
                .Select(i => store.DamageResolver.Events.Get(i).Sequence));
            Assert.Equal(queue101Before102 ? new long[] { 200, 102, 101, 101, 101, 101 } : new long[] { 200, 101, 101, 101, 101, 102 }, Enumerable.Range(0, store.ResourceResolver.Events.Count)
                .Select(i => store.ResourceResolver.Events.Get(i).Sequence));
        }


        [Fact]
        public void MassDeathOverEventCapacity_DrainsAcrossFramesWithoutDroppingKills()
        {
            using (var store = new ComponentStore())
            {
                store.AddPlayer(0, 100f, 1f, 1f, 1);
                int n = store.DamageResolver.Events.Capacity + 1;
                var ids = new int[n];
                for (int i = 0; i < n; i++)
                {
                    ids[i] = store.AddEnemy(0, 0, 1f, 1f, 1f, 1f, 0, 1);
                    store.QueueEnemyDeath(ids[i], 0);
                }

                store.ResolveEnemiesKilledThisFrame();

                Assert.Equal(store.DamageResolver.Events.Capacity, store.TotalKills);
                Assert.Equal(1, store.GetActiveEnemyCount());
                Assert.Equal(0, store.DamageResolver.EventPublicationFailures);

                store.BeginFrame();
                store.ResolveEnemiesKilledThisFrame();

                Assert.Equal(n, store.TotalKills);
                Assert.Equal(0, store.GetActiveEnemyCount());
                Assert.Equal(0, store.DamageResolver.EventPublicationFailures);
            }
        }
    }
}
