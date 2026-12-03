using System.Collections.Generic;
using System.Linq;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class SpatialGridRegressionTests
    {
        private static int Spawn(ComponentStore store, float x, float y) =>
            store.AddEnemy(x, y, 0f, 100f, 100f, 0f, 0, 1);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RangeQueryUsesCurrentCoordinatesForBothOverloads(bool moveAfterRebuild)
        {
            var store = new ComponentStore();
            var grid = store.SpatialGrid;
            int outside = Spawn(store, moveAfterRebuild ? 0.5f : -0.75f, 0.5f);
            int boundary = Spawn(store, -0.5f, 0.5f);
            int inside = Spawn(store, 0.5f, 0.5f);
            grid.Rebuild(store, new[] { outside, boundary, inside });
            if (moveAfterRebuild)
                store.SetPosition(outside, 8f, 8f);

            var list = new List<int>();
            var buffer = new int[3];
            int count = 0;
            grid.GetEnemiesInRange(store, 1.5f, 0.5f, 2, list);
            grid.GetEnemiesInRange(store, 1.5f, 0.5f, 2, buffer, ref count);

            Assert.Equal(new[] { boundary, inside }, list);
            Assert.Equal(new[] { boundary, inside }, buffer.Take(count));
        }

        [Fact]
        public void FixedPopulationSampleRejectsGridOverflowWithoutPopulationLoss()
        {
            var store = new ComponentStore();
            var ids = new int[257];
            for (int i = 0; i < ids.Length; i++)
                ids[i] = Spawn(store, 2.5f, 2.5f);

            int before = store.SpatialGrid.OverflowCount;
            store.SpatialGrid.Rebuild(store, ids);
            int dropped = store.SpatialGrid.OverflowCount - before;

            Assert.Equal(257, store.GetActiveEnemyCount());
            Assert.Equal(1, dropped);
            Assert.True(BenchmarkSystem.IsFixedPopulationCapacityValid(0, 0, 0));
            Assert.False(BenchmarkSystem.IsFixedPopulationCapacityValid(0, 0, dropped));
        }
    }
}
