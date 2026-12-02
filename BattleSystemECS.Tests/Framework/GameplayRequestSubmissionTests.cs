using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayRequestSubmissionTests
    {
        [Fact]
        public void StaleRequestProducesOneRejectionWithoutStateMutation()
        {
            var store = new ComponentStore();
            int source = store.AddEnemy(1, 1, 1, 10, 10, 1, 1, 1);
            int target = store.AddEnemy(2, 1, 1, 10, 10, 1, 1, 1);
            var stale = store.GetEntityHandle(target);
            store.DestroyEntity(target);
            var queue = new GameplayEventQueue(4, 1);
            var session = new GameplayRequestSubmissionSession();
            var request = new DamageRequest(store.GetEntityHandle(source), stale, 2, DamageType.Physical, 77);
            Assert.False(session.TrySubmit(request, store, queue, out _));
            Assert.False(session.TrySubmit(request, store, queue, out _));
            Assert.Equal(1, queue.Count);
            Assert.Equal(GameplayEventType.DamageBlocked, queue.Get(0).Type);
            Assert.Equal(0, store.GetEffectCount(source));
        }

    }
}
