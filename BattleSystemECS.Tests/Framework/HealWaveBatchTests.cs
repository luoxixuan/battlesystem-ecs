using System.Linq;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class HealWaveBatchTests
    {
        private static int Enemy(ComponentStore store, float hp = 10f) =>
            store.AddEnemy(0, 0, 1f, hp, 100f, 1f, 0, 1);

        private static ResourceRequest Health(ComponentStore store, int target, long sequence,
            float delta, ResourceOperation operation = ResourceOperation.Add,
            DamageCommitBoundary boundary = DamageCommitBoundary.GameplayResolve)
        {
            var handle = store.GetEntityHandle(target);
            return new ResourceRequest(handle, handle, new AttributeKey(3), delta, operation, 0, sequence, boundary, 0);
        }

        [Fact]
        public void ActualHealWavePublishesFullHealthFactAndPreservesGameplayBoundary()
        {
            using var store = new ComponentStore();
            store.AddPlayer(0, 100f, 1f, 1f, 1);
            store.PlayerMaxHealth[0] = store.PlayerCurrentHealth[0] = 100f;
            int full = Enemy(store, 100f);
            int wounded = Enemy(store, 30f);
            var resolver = store.ResourceResolver;
            resolver.EnableDeferred(true);
            resolver.Events.DigestEnabled = true;
            store.RandomEventActiveType[0] = 7;
            store.RandomEventParam[0] = 25f;
            store.RandomEventTimer[0] = 1f;
            Assert.True(resolver.TryApply(Health(store, full, -1, -10f,
                boundary: DamageCommitBoundary.EarlyResolve)).Deferred);

            new RandomEventSystem(store, new GameConfig()).Update(0.1f, 1, 1);

            Assert.Equal(3, resolver.PendingRequestCount);
            resolver.CommitBoundary(DamageCommitBoundary.EarlyResolve);
            Assert.Equal(90f, store.EnemyHealth[full]);
            Assert.Equal(30f, store.EnemyHealth[wounded]);
            Assert.Equal(2, resolver.PendingRequestCount);
            Assert.Single(Enumerable.Range(0, resolver.Events.Count));
            resolver.CommitBoundary(DamageCommitBoundary.GameplayResolve);
            Assert.Equal(100f, store.EnemyHealth[full]);
            Assert.Equal(55f, store.EnemyHealth[wounded]);

            Assert.True(resolver.TryEnqueueHealWave(store.ActiveEnemyIds, 25f));
            resolver.CommitBoundary(DamageCommitBoundary.GameplayResolve);
            Assert.Equal(100f, store.EnemyHealth[full]); // Zero net heal still publishes.
            Assert.Equal(80f, store.EnemyHealth[wounded]);
            var actual = Enumerable.Range(0, resolver.Events.Count).Select(resolver.Events.Get).ToArray();
            Assert.Equal(new[] { GameplayEventType.DamageApplied, GameplayEventType.HealApplied,
                GameplayEventType.HealApplied, GameplayEventType.HealApplied, GameplayEventType.HealApplied },
                actual.Take(5).Select(x => x.Type));
            Assert.Equal(new[] { full, wounded, full, wounded }, actual.Skip(1).Select(x => x.Target.Index));
            Assert.All(actual.Skip(1), x => Assert.Equal(x.Source, x.Target));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void InterleavingKeepsSortedOrderAndHooksLeaveReentrantRequestPending(bool withHook)
        {
            using var store = new ComponentStore();
            int enemy = Enemy(store);
            var resolver = store.ResourceResolver;
            resolver.EnableDeferred(true);
            Assert.True(resolver.TryApply(Health(store, enemy, 30, 20f)).Deferred);
            Assert.True(resolver.TryApply(Health(store, enemy, 10, 30f)).Deferred);
            Assert.True(resolver.TryApply(Health(store, enemy, 20, 50f, ResourceOperation.Set)).Deferred);
            Assert.True(resolver.TryApply(Health(store, enemy, 31, 10f)).Deferred);
            int callbacks = 0;
            if (withHook) resolver.BeforeStateCommit = (sequence, _) =>
            {
                callbacks++;
                if (sequence != 10) return;
                resolver.CommitBoundary(DamageCommitBoundary.GameplayResolve); // Cannot recurse into batch.
                Assert.True(resolver.TryApply(Health(store, enemy, 40, 5f)).Deferred);
            };
            resolver.CommitBoundary(DamageCommitBoundary.GameplayResolve);
            Assert.Equal(80f, store.EnemyHealth[enemy]);
            Assert.Equal(withHook ? 4 : 0, callbacks);
            Assert.Equal(new long[] { 10, 20, 30, 31 },
                Enumerable.Range(0, resolver.Events.Count).Select(i => resolver.Events.Get(i).Sequence));
            Assert.Equal(withHook ? 1 : 0, resolver.PendingRequestCount);
            resolver.CommitBoundary(DamageCommitBoundary.GameplayResolve);
            Assert.Equal(withHook ? 85f : 80f, store.EnemyHealth[enemy]);
            Assert.Equal(withHook ? 5 : 0, callbacks);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void IncompleteCapacityKeepsSortedPrefixRatherThanRejectingWholeBatch(bool reserveOne)
        {
            using var store = new ComponentStore();
            int first = Enemy(store);
            int second = Enemy(store);
            var resolver = store.ResourceResolver;
            resolver.EnableDeferred(true);
            var filler = new GameplayEvent(GameplayEventType.AbilityRejected, default, default, -100L);
            for (int i = 0; i < resolver.Events.Capacity - (reserveOne ? 2 : 1); i++)
                Assert.True(resolver.Events.TryPublish(filler, critical: true));
            using var reservation = reserveOne ? GameplayEventQueue.TryReserveAtomic(store.DamageResolver.Events, 0,
                resolver.Events, 1) : null;
            if (reserveOne) Assert.NotNull(reservation);
            Assert.True(resolver.TryApply(Health(store, second, 102, 30f)).Deferred);
            Assert.True(resolver.TryApply(Health(store, first, 101, 30f)).Deferred);

            resolver.CommitBoundary(DamageCommitBoundary.GameplayResolve);

            Assert.Equal(40f, store.EnemyHealth[first]);
            Assert.Equal(10f, store.EnemyHealth[second]);
            Assert.Equal(1, resolver.GetRejectionCount(ResourceRejectionReason.RequestQueueOverflow));
            Assert.Equal(0, resolver.RequestOverflowCount); // Commit rejection, not admission overflow.
            Assert.Equal(0, resolver.EventOverflowCount); // Preflight should not report queue overrun.
            Assert.Equal(101L, resolver.Events.Get(resolver.Events.Count - 1).Sequence);
        }

        [Fact]
        public void StaleHandleMidRunKeepsIdentityAndRemainingHealFacts()
        {
            using var store = new ComponentStore();
            int first = Enemy(store);
            int stale = Enemy(store);
            int later = Enemy(store);
            var resolver = store.ResourceResolver;
            resolver.EnableDeferred(true);
            Assert.True(resolver.TryEnqueueHealWave(store.ActiveEnemyIds, 25f));
            store.DestroyEntity(stale);
            Assert.Equal(stale, Enemy(store, 60f));

            resolver.CommitBoundary(DamageCommitBoundary.GameplayResolve);

            Assert.Equal(35f, store.EnemyHealth[first]);
            Assert.Equal(60f, store.EnemyHealth[stale]);
            Assert.Equal(35f, store.EnemyHealth[later]);
            Assert.Equal(1, resolver.StaleHandleRejectedCount);
            Assert.Equal(new[] { first, later }, Enumerable.Range(0, resolver.Events.Count)
                .Select(i => resolver.Events.Get(i).Target.Index));
        }

        [Fact]
        public void GlobalPendingCapacityCountsBothBucketsAndRecordsHealWaveOverflow()
        {
            using var store = new ComponentStore();
            int first = Enemy(store);
            int second = Enemy(store);
            var resolver = store.ResourceResolver;
            resolver.EnableDeferred(true);
            for (int i = 0; i < ResourceResolver.MaxPendingRequests - 1; i++)
                Assert.True(resolver.TryApply(Health(store, second, i, 0f,
                    boundary: DamageCommitBoundary.EarlyResolve)).Deferred);
            Assert.True(resolver.TryEnqueueHealWave(store.ActiveEnemyIds, 25f));
            Assert.Equal(ResourceResolver.MaxPendingRequests, resolver.PendingRequestCount);
            Assert.Equal(ResourceResolver.MaxPendingRequests, resolver.PeakPendingRequestCount);
            Assert.Equal(1, resolver.RequestOverflowCount);
            Assert.Equal(1, resolver.GetRejectionCount(ResourceRejectionReason.RequestQueueOverflow));

            resolver.CommitBoundary(DamageCommitBoundary.GameplayResolve);
            Assert.Equal(35f, store.EnemyHealth[first]);
            Assert.Equal(10f, store.EnemyHealth[second]);
            Assert.Equal(ResourceResolver.MaxPendingRequests - 1, resolver.PendingRequestCount);
            resolver.BeginFrame();
            Assert.Equal(ResourceResolver.MaxPendingRequests - 1, resolver.UnconsumedRequestCount);
            Assert.Equal(0, resolver.PendingRequestCount);
        }
    }
}
