using System;
using System.Threading;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayEventQueueSerialReadTests
    {
#if DEBUG
        [Fact]
        public void BoundBattleRejectsQueueReadAndPublicationFromNonOwnerThread()
        {
            using var store = new ComponentStore();
            var queue = store.DamageResolver.Events;
            var evt = new GameplayEvent(GameplayEventType.HitConfirmed, default, default, 1L);
            Assert.True(queue.TryPublish(evt));
            store.BindOwnerThread();

            Exception? ownerError = null;
            Exception? readError = null;
            Exception? publishError = null;
            var worker = new Thread(() =>
            {
                ownerError = Record.Exception(() => store.AssertOwnerThread());
                readError = Record.Exception(() => { _ = queue.GetSerialRef(0).Type; });
                publishError = Record.Exception(() => { queue.TryPublish(evt); });
            });
            worker.IsBackground = true;
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(5)), "Owner-thread guard should fail promptly.");

            Assert.IsType<InvalidOperationException>(ownerError);
            Assert.IsType<InvalidOperationException>(readError);
            Assert.IsType<InvalidOperationException>(publishError);
            Assert.Equal(1, queue.Count);
            Assert.Equal(GameplayEventType.HitConfirmed, queue.GetSerialRef(0).Type);
            Assert.True(queue.TryPublish(evt));
            Assert.Equal(2, queue.Count);
        }
#endif
    }
}
