using BattleSystemECS.Core.GAS;
using BattleSystemECS.Core;
using BattleSystemECS.Components;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayEventQueueTests
    {
        [Fact]
        public void DigestIncludesSemanticPayloadAndStableMergeOrder()
        {
            var first = new GameplayEvent(GameplayEventType.DamageApplied, default(EntityHandle),
                default(EntityHandle), default(EffectHandle), default(EffectId), 1L,
                producerIndex: 2, flags: DamageFlags.IgnoreArmor, tag: new TagId(3));
            var second = new GameplayEvent(GameplayEventType.HitConfirmed, default(EntityHandle),
                default(EntityHandle), default(EffectHandle), default(EffectId), 2L,
                producerIndex: 1, flags: DamageFlags.None, tag: new TagId(1));
            var reverseSource = new GameplayEventQueue(4);
            var sortedSource = new GameplayEventQueue(4);
            Assert.True(reverseSource.TryPublish(second));
            Assert.True(reverseSource.TryPublish(first));
            Assert.True(sortedSource.TryPublish(first));
            Assert.True(sortedSource.TryPublish(second));

            var reverseDestination = new GameplayEventQueue(4);
            var sortedDestination = new GameplayEventQueue(4);
            reverseDestination.DigestEnabled = true;
            sortedDestination.DigestEnabled = true;
            Assert.True(reverseDestination.TryMerge(reverseSource, GameplayEventOrdering.Compare));
            Assert.True(sortedDestination.TryMerge(sortedSource, GameplayEventOrdering.Compare));
            // 源队列先按 sequence/entity 归并再累计 digest，不依赖发布运气。
            Assert.Equal(sortedDestination.SequenceDigest, reverseDestination.SequenceDigest);
            Assert.Equal(2, reverseDestination.PublishedCount);

            var preexisting = new GameplayEventQueue(4);
            var preexistingExpected = new GameplayEventQueue(4);
            preexisting.DigestEnabled = true;
            preexistingExpected.DigestEnabled = true;
            Assert.True(preexisting.TryPublish(second));
            Assert.True(preexistingExpected.TryPublish(second));
            Assert.True(preexistingExpected.TryPublish(first));
            var oneItemSource = new GameplayEventQueue(4);
            Assert.True(oneItemSource.TryPublish(first));
            Assert.True(preexisting.TryMerge(oneItemSource, GameplayEventOrdering.Compare));
            Assert.Equal(preexistingExpected.SequenceDigest, preexisting.SequenceDigest);
            Assert.Equal(2, preexisting.PublishedCount);

            var payloadSource = new GameplayEventQueue(4);
            Assert.True(payloadSource.TryPublish(new GameplayEvent(GameplayEventType.DamageApplied,
                default(EntityHandle), default(EntityHandle), default(EffectHandle), default(EffectId),
                1L, producerIndex: 2, flags: DamageFlags.IgnoreShield, tag: new TagId(3))));
            Assert.True(payloadSource.TryPublish(second));
            var payloadDestination = new GameplayEventQueue(4);
            payloadDestination.DigestEnabled = true;
            Assert.True(payloadDestination.TryMerge(payloadSource, GameplayEventOrdering.Compare));
            Assert.NotEqual(sortedDestination.SequenceDigest, payloadDestination.SequenceDigest);
        }

        [Fact]
        public void SuccessfulDamageAndResourceCommitsAllocateNoManagedBytesAfterWarmup()
        {
            using (var store = new ComponentStore())
            {
                store.AddPlayer(0, 100f, 1f, 1f, 1);
                store.PlayerMaxMana[0] = 100000f;
                int enemy = store.AddEnemy(0, 0, 1f, 100000f, 100000f, 1f, 1, 1);
                var source = store.GetEntityHandle(0);
                var target = store.GetEntityHandle(enemy);
                var damage = new DamageRequest(source, target, 1f, DamageType.True, 1L, ownerPlayerId: 0);
                var resource = new ResourceRequest(source, source, new AttributeKey(7), 1f, 2L, ownerPlayerId: 0);
                var shield = new ShieldRequest(source, source, 1f, 1f, ClockId.Combat, 3L);

                for (int i = 0; i < 32; i++)
                {
                    Assert.True(store.DamageResolver.TryApply(damage).Accepted);
                    Assert.True(store.ResourceResolver.TryApply(resource).Accepted);
                    Assert.True(store.ResourceResolver.TryApply(shield, 0).Accepted);
                    store.DamageResolver.Events.Clear();
                    store.ResourceResolver.Events.Clear();
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 256; i++)
                {
                    store.DamageResolver.TryApply(damage);
                    store.ResourceResolver.TryApply(resource);
                    store.ResourceResolver.TryApply(shield, 0);
                    store.DamageResolver.Events.Clear();
                    store.ResourceResolver.Events.Clear();
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

                Assert.Equal(0, allocated);
            }
        }

        private sealed class TrackingBufferPool : GameplayEventQueue.IBufferPool
        {
            private readonly bool _throwOnRent;
            internal TrackingBufferPool(bool throwOnRent = false) { _throwOnRent = throwOnRent; }
            internal int RentCount { get; private set; }
            internal int ReturnCount { get; private set; }
            internal bool LastClearRequested { get; private set; }
            public GameplayEvent[] Rent(int minimumLength)
            {
                RentCount++;
                if (_throwOnRent) throw new InvalidOperationException("controlled rent failure");
                return new GameplayEvent[minimumLength];
            }
            public void Return(GameplayEvent[] buffer, bool clearArray)
            {
                ReturnCount++;
                LastClearRequested = clearArray;
                if (clearArray) Array.Clear(buffer, 0, buffer.Length);
            }
        }
    }
}
