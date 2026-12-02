using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class EntityTombstoneTests
    {
        [Fact]
        public void StaleGenerationDamageIsDiscardedAndDiagnosed()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 3f, 1f, 1f, 1);
            int enemy = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            var stale = store.GetEntityHandle(enemy);
            store.DestroyEntity(enemy);
            int recycled = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            Assert.Equal(enemy, recycled);
            long before = store.DamageResolver.StaleHandleRejectedCount;
            var result = store.DamageResolver.TryApplyValidated(
                new DamageRequest(store.GetEntityHandle(0), stale, 1f, DamageType.True, 12L, ownerPlayerId: 0));
            Assert.False(result.Accepted);
            Assert.Equal(DamageRejectionReason.InvalidTarget, result.Reason);
            Assert.Equal(10f, store.EnemyHealth[recycled]);
            Assert.Equal(before + 1, store.DamageResolver.StaleHandleRejectedCount);
        }
    }
}
