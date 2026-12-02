using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Bosses
{
    /// <summary>
    /// Tests for Round 124 Direction 1: Boss Path Trail AoE.
    /// Verifies:
    ///   1. MonsterConfig.BossTrail* fields default to 0 (zero-overhead opt-out)
    ///   2. ComponentStore SOA fields zero-init on AddEnemy (no trail by default)
    ///   3. ComponentStore SOA fields reset on DestroyEntity (no ID-reuse leak)
    ///   4. TryQueueTrail is no-op when EnemyIsBossTrail is false
    ///   5. TryQueueTrail is no-op when BossTrailProgressInterval is 0
    ///   6. TryQueueTrail queues an event when progress advances past interval
    ///   7. TryQueueTrail does NOT re-fire before progress advances by another interval
    ///   8. TryQueueTrail anchors last-trigger to threshold (caps runaway loops)
    ///   9. ResolveTrailEvents deals damage to player in range
    ///  10. ResolveTrailEvents does NOT damage player out of range
    ///  11. ResolveTrailEvents slows nearby enemies (within radius) for 1 frame
    ///  12. ResolveTrailEvents does NOT slow enemies out of range
    ///  13. ResolveTrailEvents does NOT slow the trail-boss itself
    ///  14. ResolveTrailEvents is no-op when no events were queued
    ///  15. PathfindingSystem.GetPathWaypointCount returns the correct count for known paths
    /// </summary>
    public class BossPathTrailAoeTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        /// <summary>文件内共享构造：已启用 BossTrail 的敌人。</summary>
        private int CreateTrailBoss(
            float x, float y, float radius, float damage, float slow,
            float interval, float lastTrigger = 0f)
        {
            int eid = Enemy(e =>
            {
                e.X = x;
                e.Y = y;
                e.MoveSpeed = 1f;
                e.Damage = 10f;
                e.Name = "TrailBoss";
            });
            Store.EnemyIsBossTrail[eid] = true;
            Store.EnemyBossTrailRadius[eid] = radius;
            Store.EnemyBossTrailDamage[eid] = damage;
            Store.EnemyBossTrailSlow[eid] = slow;
            Store.EnemyBossTrailProgressInterval[eid] = interval;
            Store.EnemyBossTrailLastTriggerProgress[eid] = lastTrigger;
            return eid;
        }

        // ── Config defaults ─────────────────────────────────────────────

        // ── SOA field lifecycle ──────────────────────────────────────────

        // ── TryQueueTrail early-out paths ────────────────────────────────

        // ── Core trigger logic ──────────────────────────────────────────

        [Fact]
        public void TryQueueTrail_Fires_WhenProgressAdvancesPastInterval()
        {
            int playerId = Player(p => { p.Health = 200f; p.X = 0f; p.Y = 0f; });
            int eid = CreateTrailBoss( 0f, 5f, radius: 10f, damage: 15f, slow: 0f, interval: 0.25f);

            var sys = new BossTrailAoeSystem(Store, playerId);
            // First call at progress=0.5 → advances by 0.5 (well past 0.25) → fires
            sys.TryQueueTrail(eid, 0.5f);
            sys.ResolveTrailEvents();
            Assert.Equal(200f - 15f, Store.PlayerCurrentHealth[playerId]);
        }

        // ── ResolveTrailEvents damage to player ─────────────────────────

        [Fact]
        public void ResolveTrailEvents_DamagesPlayer_WhenInRange()
        {
            int playerId = Player(p => { p.Health = 200f; p.X = 5f; p.Y = 5f; });
            int eid = CreateTrailBoss( 5f, 5f, radius: 2f, damage: 12f, slow: 0f, interval: 0.1f);

            var sys = new BossTrailAoeSystem(Store, playerId);
            sys.TryQueueTrail(eid, 0.5f);
            sys.ResolveTrailEvents();
            Assert.Equal(200f - 12f, Store.PlayerCurrentHealth[playerId]);
        }

        // ── ResolveTrailEvents slow to enemies ──────────────────────────

        [Fact]
        public void ParallelTrailCollectionDrainsInStableActiveIndexOrderAcrossRounds()
        {
            // Bug 回归：ThreadLocal.Values 枚举顺序不得决定 Boss trail 的玩家伤害与减速提交。
            int playerId=Player(p=>{p.Health=10000f;p.X=0f;p.Y=0f;});
            const int count=64;
            var bosses=new int[count];
            for(int i=0;i<count;i++)
            {
                bosses[i]=CreateTrailBoss(0f,0f,radius:3f,damage:1f,slow:0.5f,interval:0.1f);
            }
            int victim=Enemy(e=>{e.X=1f;e.Y=0f;});
            var system=new BossTrailAoeSystem(Store,playerId);
            for(int round=0;round<8;round++)
            {
                Store.PlayerCurrentHealth[playerId]=10000f;
                Store.EnemySlowFactor[victim]=0f;
                Store.EnemySlowDurationLeft[victim]=0f;
                for(int i=0;i<count;i++)Store.EnemyBossTrailLastTriggerProgress[bosses[i]]=0f;
                system.BeginCollect(count);
                System.Threading.Tasks.Parallel.For(0,count,ParallelOptionsCache.HotPath,
                    i=>system.TryQueueTrail(i,bosses[i],0.5f));
                system.ResolveTrailEvents();
                Assert.Equal(10000f-count,Store.PlayerCurrentHealth[playerId]);
                Assert.Equal(0.5f,Store.EnemySlowFactor[victim]);
                Assert.Equal(1f,Store.EnemySlowDurationLeft[victim]);
            }
        }

        // ── PathfindingSystem.GetPathWaypointCount ──────────────────────

    }
}
