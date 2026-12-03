using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tesla 链式闪电目标上限：每发链式闪电最多命中主目标 + 2 跳（共 3 个目标），
    /// 一个统一数字、所有链式闪电共用，不按塔类型分流。旧行为是主目标 + 3 跳（4 个目标）。
    ///
    /// 主目标与其它塔一样承受基础伤害（TowerAttackSystem 的 Tesla 分支同时加
    /// Damage 与 Chain；跳链结算不重复命中主目标）。此前主目标伤害曾缺失
    /// （只加 Chain 不加 Damage），已随本文件一并修复并钉住：单敌人场景下
    /// 主目标 7 发共受 140 点伤害。
    /// </summary>
    public sealed class TeslaChainCapTests
    {
        private const float StartHealth = 100000f;

        private static (TestWorld world, int[] enemies) BuildScenario(int enemyCount)
        {
            var world = new TestWorld();
            // 10 个敌人紧贴成簇，全部在塔射程（4）内、且彼此间距 ≤ 2，链式每跳都能找到下一个目标
            var positions = new (float x, float y)[]
            {
                (5f, 6f), (6f, 6f), (6f, 5f), (6f, 4f), (5f, 4f),
                (4f, 4f), (4f, 5f), (4f, 6f), (7f, 5f), (5f, 7f),
            };
            var enemies = new int[enemyCount];
            for (int i = 0; i < enemyCount; i++)
            {
                int k = i;
                enemies[i] = world.Enemy(e => { e.X = positions[k].x; e.Y = positions[k].y; e.MoveSpeed = 0f; e.Health = StartHealth; e.Damage = 0f; });
            }
            world.RawTower(5, 4, TowerType.Tesla, 20f, 4, 1f);
            return (world, enemies);
        }

        private static int CountDamaged(TestWorld world, int[] enemies)
        {
            int damaged = 0;
            foreach (int id in enemies)
                if (world.Store.EnemyHealth[id] < StartHealth) damaged++;
            return damaged;
        }

        private static void RunFrames(TestWorld world, int frames)
        {
            var attack = new TowerAttackSystem(world.Store, world.Renderer);
            for (int frame = 0; frame < frames; frame++)
            {
                world.Store.BeginFrame();
                world.Store.RebuildSpatialGrid();
                attack.SetTurn(frame);
                attack.Update(1f);
                world.Store.ResolveEnemiesKilledThisFrame();
            }
        }

        [Fact]
        public void ChainShotHitsAtMostTwoHopTargets()
        {
            var (world, enemies) = BuildScenario(10);
            using (world)
            {
                // 8 帧 = 8 发；跳链伤害因乒乓队列滞后一帧结算，8 帧内跳链命中 7 次；
                // 每发主目标 + 最多 2 跳。旧上限 3 跳时会伤到第 4 个，1 跳时只伤到 2 个
                RunFrames(world, 8);
                Assert.Equal(3, CountDamaged(world, enemies));
            }
        }

        [Fact]
        public void ChainShotStillChainsToSecondHop()
        {
            var (world, enemies) = BuildScenario(3);
            using (world)
            {
                // 只有 3 个敌人在射程内时，主目标 + 两跳都应命中：上限不能把第 2 跳也砍掉
                RunFrames(world, 8);
                Assert.Equal(3, CountDamaged(world, enemies));
            }
        }

        [Fact]
        public void PrimaryTargetTakesBaseDamage()
        {
            // 钉住 Tesla 主目标伤害：单敌人场景下没有跳链目标，主目标每发应受
            // 基础伤害 20。塔从第 0 帧起每帧开火，8 帧共 8 发、160 点；主目标伤害
            // 在基础伤害阶段同帧结算，不受跳链乒乓队列滞后一帧的影响。
            // 修复前此处为 0（主目标从不受伤）。
            var (world, enemies) = BuildScenario(1);
            using (world)
            {
                RunFrames(world, 8);
                Assert.Equal(StartHealth - 8 * 20f, world.Store.EnemyHealth[enemies[0]], 3);
            }
        }
    }
}
