using System.Collections.Generic;
using System.Linq;
using System.IO;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class DamageResolverGoldenTests
    {
        [Fact]
        public void RepeatedDeathRequestsPublishOnlyOneEntry()
        {
            using (var store = new ComponentStore())
            {
                int enemy = store.AddEnemy(0, 0, 1f, 1f, 1f, 1f, 1, 1);
                store.BindOwnerThread();
                for (int i = 0; i < 64; i++) store.QueueEnemyDeath(enemy, 0);
                Assert.Equal(1, store.DeathEnqueueCount);
                store.ResolveEnemiesKilledThisFrame();
                Assert.Equal(1, store.TotalKills);
                Assert.False(store.EnemyActive[enemy]);
            }
        }

        [Fact]
        public void DeferredDamageIsCommittedOnlyAtItsBoundary()
        {
            using (var store = new ComponentStore())
            {
                store.AddPlayer(0, 3f, 1f, 1f, 1);
                int enemy = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
                var request = new DamageRequest(store.GetEntityHandle(0), store.GetEntityHandle(enemy), 2f,
                    DamageType.True, ElementType.None, DamageFlags.None, DamageAmountStage.Raw,
                    DamageCommitBoundary.EarlyResolve, 11L, ownerPlayerId: 0);
                store.DamageResolver.EnableDeferred(true);
                var submitted = store.DamageResolver.TryApply(request);
                Assert.True(submitted.Accepted);
                Assert.True(submitted.Deferred);
                Assert.Equal(10f, store.EnemyHealth[enemy]);
                store.DamageResolver.CommitBoundary(DamageCommitBoundary.EarlyResolve);
                Assert.Equal(8f, store.EnemyHealth[enemy]);
                Assert.False(store.DamageResolver.PendingRequestCount > 0);
            }
        }

        [Fact]
        public void ValidatedDamageRejectsStaleGenerationEvenWhenIndexIsReused()
        {
            using (var store = new ComponentStore())
            {
                store.AddPlayer(0, 3f, 1f, 1f, 1);
                int enemy = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
                var staleTarget = store.GetEntityHandle(enemy);
                store.DestroyEntity(enemy);
                int recycled = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
                Assert.Equal(enemy, recycled);
                var request = new DamageRequest(store.GetEntityHandle(0), staleTarget, 1f, DamageType.True, 12L, ownerPlayerId: 0);
                var result = store.DamageResolver.TryApplyValidated(request);
                Assert.False(result.Accepted);
                Assert.Equal(DamageRejectionReason.InvalidTarget, result.Reason);
                Assert.Equal(10f, store.EnemyHealth[recycled]);
            }
        }

        [Fact]
        public void ReflectProvenanceIsAcceptedAndSameChainRecursionIsRejected()
        {
            using (var store = new ComponentStore())
            {
                store.AddPlayer(0, 3f, 1f, 1f, 1);
                int enemy = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
                var source = store.GetEntityHandle(0);
                var target = store.GetEntityHandle(enemy);
                var accepted = store.DamageResolver.TryApply(new DamageRequest(source, target, 1f, DamageType.True,
                    ElementType.None, DamageFlags.Reflect, DamageAmountStage.Raw, DamageCommitBoundary.GameplayResolve,
                    90L, parentSequence: 89L, ownerPlayerId: 0, provenanceId: 500L, provenanceDepth: 1));
                Assert.True(accepted.Accepted);
                Assert.Equal(DamageFlags.Reflect, store.DamageResolver.Events.Get(0).Flags);
                var secondHop = store.DamageResolver.TryApply(new DamageRequest(source, target, 1f, DamageType.True,
                    ElementType.None, DamageFlags.Reflect, DamageAmountStage.Raw, DamageCommitBoundary.GameplayResolve,
                    91L, parentSequence: 90L, ownerPlayerId: 0, provenanceId: 500L, provenanceDepth: 2));
                Assert.True(secondHop.Accepted);
                var overDepth = store.DamageResolver.TryApply(new DamageRequest(source, target, 1f, DamageType.True,
                    ElementType.None, DamageFlags.Reflect, DamageAmountStage.Raw, DamageCommitBoundary.GameplayResolve,
                    92L, parentSequence: 91L, ownerPlayerId: 0, provenanceId: 500L, provenanceDepth: 5));
                Assert.False(overDepth.Accepted);
                Assert.Equal(DamageRejectionReason.UnsupportedFlags, overDepth.Reason);
                var recursive = store.DamageResolver.TryApply(new DamageRequest(source, target, 1f, DamageType.True,
                    ElementType.None, DamageFlags.Reflect, DamageAmountStage.Raw, DamageCommitBoundary.GameplayResolve,
                    93L, parentSequence: 93L, ownerPlayerId: 0, provenanceId: 500L, provenanceDepth: 2));
                Assert.False(recursive.Accepted);
            }
        }

    }
}
