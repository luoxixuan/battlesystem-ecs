using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    public sealed class CombatHotPathAllocationTests : BattleTestBase
    {
        private static T Bind<T>(object target, string name) where T : Delegate =>
            (T)target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate(typeof(T), target);

        [Fact]
        public void HitAndCritDispatch_PreservesPayloadAndOrderWithoutAllocatingWhenSubscribed()
        {
            var events = new EventBus();
            int calls = 0;
            EnemyHitEvent lastHit = default, lastCrit = default;
            events.EnemyHit.Subscribe(e => { lastHit = e; calls++; });
            events.EnemyCrit.Subscribe(e => { lastCrit = e; calls *= 2; });
            var player = new PlayerTowerAttackSystem(Store, Renderer, 0, Config, null, events);
            var publish = Bind<Action<int, int, float, bool>>(player, "PublishHitEvent");

            publish(10, 2, 4.5f, true);
            Assert.Equal(2, calls);
            Assert.Equal(10, lastHit.EnemyId);
            Assert.Equal(2, lastHit.AttackerId);
            Assert.Equal((byte)0, lastHit.AttackerKind);
            Assert.Equal(4.5f, lastHit.Damage);
            Assert.True(lastHit.IsCrit);
            Assert.Equal(lastHit, lastCrit);

            var tower = new TowerAttackSystem(Store, Renderer, null, 10, events);
            var publishTower = Bind<Action<int, int, float, bool>>(tower, "PublishTowerHitEvent");
            publishTower(10, 7, 8f, true);
            Assert.Equal((byte)1, lastHit.AttackerKind);
            Assert.Equal(7, lastHit.AttackerId);
            Assert.Equal(8f, lastHit.Damage);
            Assert.Equal(lastHit, lastCrit);

            calls = 0;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 8192; i++) (i % 2 == 0 ? publish : publishTower)(10, 2, 4.5f, false);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            Assert.Equal(8192, calls);
            Assert.False(lastHit.IsCrit);
            Assert.True(lastCrit.IsCrit);
        }

        [Fact]
        public void TowerKillDrain_UsesOldBagOrderAcrossProducersAndParksCallbackEnqueues()
        {
            const int delayed = 99;
            var oldBag = new ConcurrentBag<(int, int, int)>();
            void Produce(int start)
            {
                for (int i = start; i < start + 3; i++)
                {
                    Store.QueueTowerKill(i, 0, 8);
                    oldBag.Add((i, 0, 8));
                }
            }
            var first = new Thread(() => Produce(10));
            var second = new Thread(() => Produce(20));
            first.Start();
            first.Join();
            second.Start();
            second.Join();

            var delivered = new List<(int, int, int)>();
            Store.OnTowerKill += (enemy, player, tower) =>
            {
                delivered.Add((enemy, player, tower));
                if (enemy == 12) Store.QueueTowerKill(delayed, 0, 8);
            };
            var drain = Bind<Action>(Store, "ResolveTowerKillsThisFrame");
            drain();
            Assert.Equal(oldBag.ToArray(), delivered.ToArray());
            drain();
            Assert.Equal((delayed, 0, 8), delivered[delivered.Count - 1]);
            Assert.Equal(7, delivered.Count);
        }

        [Fact]
        public void TowerKillDrain_WarmedEmptyAndSubscribedPathsDoNotAllocate()
        {
            int notices = 0;
            Store.OnTowerKill += (_, _, _) => notices++;
            var drain = Bind<Action>(Store, "ResolveTowerKillsThisFrame");
            for (int i = 0; i < 20; i++)
            {
                Store.QueueTowerKill(10, 0, 8);
                drain();
                drain();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1024; i++)
            {
                Store.QueueTowerKill(10, 0, 8);
                drain();
                drain();
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            Assert.Equal(1044, notices);
        }

        [Fact]
        public void EntityRecycle_PreservesLifoAndGenerationWithoutAllocating()
        {
            int first = Store.CreateEntity();
            int second = Store.CreateEntity();
            var firstHandle = Store.GetEntityHandle(first);
            var secondHandle = Store.GetEntityHandle(second);
            Store.DestroyEntity(first);
            Store.DestroyEntity(second);
            Assert.Equal(second, Store.CreateEntity());
            Assert.Equal(first, Store.CreateEntity());
            Assert.NotEqual(firstHandle.Generation, Store.GetEntityHandle(first).Generation);
            Assert.NotEqual(secondHandle.Generation, Store.GetEntityHandle(second).Generation);

            int next = first;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1024; i++)
            {
                Store.DestroyEntity(next);
                next = Store.CreateEntity();
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            Assert.Equal(first, next);
        }
        [Fact]
        public void Effectiveness_UsesOrdinalEnemyNamesAndDoesNotAllocateOnLookup()
        {
            int target = Enemy(e => e.Name = "Swarm|Custom");
            int unknown = Enemy(e => e.Name = "swarm|custom");
            var attack = new TowerAttackSystem(Store, Renderer);
            Config.TowerEffectivenessMatrix["1|Swarm|Custom"] = 1.3f;
            Config.TowerEffectivenessMatrix["01|Swarm|Custom"] = 8f;
            attack.SetGameConfig(Config);
            var lookup = Bind<Func<int, int, float>>(attack, "GetEffectivenessMultiplier");
            Assert.Equal(1.3f, lookup(1, target));
            Assert.Equal(1f, lookup(1, unknown));
            Assert.Equal(1f, lookup(2, target));

            float sum = 0f;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 8192; i++) sum += lookup(1, target);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            Assert.True(sum > 8192);
        }

        [Fact]
        public void Effectiveness_PreSetupAndCustomCompositeComparerKeepLegacySemantics()
        {
            int target = Enemy(e => e.Name = "Swarm");
            var attack = new TowerAttackSystem(Store, Renderer);
            var lookup = Bind<Func<int, int, float>>(attack, "GetEffectivenessMultiplier");
            Assert.Equal(1f, lookup(1, target));
            Config.TowerEffectivenessMatrix = new Dictionary<string, float>(new EnemySuffixComparer())
            {
                ["1|Swarm"] = 1.3f
            };
            attack.SetGameConfig(Config);
            Assert.Equal(1.3f, lookup(2, target));
        }

        private sealed class EnemySuffixComparer : IEqualityComparer<string>
        {
            private static string Suffix(string value) => value.Substring(value.IndexOf('|') + 1);
            public bool Equals(string? x, string? y) =>
                x == null || y == null ? x == y : StringComparer.Ordinal.Equals(Suffix(x), Suffix(y));
            public int GetHashCode(string value) => StringComparer.Ordinal.GetHashCode(Suffix(value));
        }
    }
}
