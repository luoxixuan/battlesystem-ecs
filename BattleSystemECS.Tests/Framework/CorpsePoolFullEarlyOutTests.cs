using BattleSystemECS.Core;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class CorpsePoolFullEarlyOutTests
    {
        private static int Queue(ComponentStore store, string monsterName = "corpse") =>
            store.NecromancerQueueCorpse(0, 3, 5, monsterName, 0.5f, 12);

        private static void Fill(ComponentStore store)
        {
            for (int i = 0; i < ComponentStore.MAX_CORPSE_QUEUE; i++)
                Assert.Equal(i, Queue(store));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FullQueueRejectsAndWrappedQueueFillsHolesInCursorOrder(bool enableEarlyOut)
        {
            var store = new ComponentStore { EnableCorpseFullEarlyOut = enableEarlyOut };
            Fill(store);
            int last = ComponentStore.MAX_CORPSE_QUEUE - 1;
            Assert.True(store.IsCorpseSlotActive(last));
            Assert.Equal(-1, Queue(store));
            Assert.Equal(-1, Queue(store));

            store.ExpireCorpse(7);
            store.ExpireCorpse(7);
            Assert.False(store.IsCorpseSlotActive(7));
            Assert.Equal(7, Queue(store, "new"));
            Assert.Equal("new", store.CorpseMonsterType[7]);
            Assert.Equal(-1, Queue(store));

            store.ExpireCorpse(2);
            store.ExpireCorpse(last);
            Assert.Equal(last, Queue(store));
            Assert.Equal(2, Queue(store));
            Assert.Equal(-1, Queue(store));
        }

        [Fact]
        public void RetainedMutableArrayCanStillFreeSlotsAfterFullQueueWasTracked()
        {
            var store = new ComponentStore();
            Fill(store);
            Assert.Equal(-1, Queue(store));

            bool[] retained = store.CorpseActive;
            retained[11] = false;
            Assert.Equal(11, Queue(store));
            Assert.True(retained[11]);
            Assert.Equal(-1, Queue(store));

            retained[3] = false;
            retained[15] = false;
            Assert.Equal(15, Queue(store));
            Assert.Equal(3, Queue(store));
            Assert.Equal(-1, Queue(store));
        }

        [Fact]
        public void AssignedArrayRemainsAuthoritativeAfterQueueWasFull()
        {
            var store = new ComponentStore();
            Fill(store);
            var replacement = new bool[ComponentStore.MAX_CORPSE_QUEUE];
            replacement[0] = true;
            store.CorpseActive = replacement;

            Assert.Equal(1, Queue(store));
            Assert.True(replacement[1]);
            Assert.Same(replacement, store.CorpseActive);
            Assert.False(store.IsCorpseSlotActive(2));
        }
    }
}
