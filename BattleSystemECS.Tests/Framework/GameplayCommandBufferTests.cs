using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayCommandBufferTests
    {
        [Fact]
        public void MergeCapacityFailureIsAtomic()
        {
            var destination = new CommandBuffer<GameplayEvent>(2);
            var source = new CommandBuffer<GameplayEvent>(2);
            var value = new GameplayEvent(GameplayEventType.HitConfirmed, default(EntityHandle), default(EntityHandle), 0);
            Assert.True(destination.TryAdd(value));
            Assert.True(source.TryAdd(value));
            Assert.True(source.TryAdd(value));
            Assert.False(destination.TryMerge(source, GameplayEventOrdering.Compare));
            Assert.Equal(1, destination.Count);
            Assert.Equal(CommandRejection.Capacity, destination.LastRejection);
        }

    }
}
