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
    /// 注意：计数只算跳链目标，不含主目标——Tesla 的主目标伤害目前没有入队
    /// （TowerAttackSystem 的 Tesla 分支只加 Chain 不加 Damage，而链式结算注释却
    /// 假定主目标伤害“已由 _damageQueue 处理”；master 上即如此，是既有问题，
    /// 本次只钉住跳链上限，不顺手修它）。因此 10 个敌人一簇时受伤的是 2 个
    /// （第 1、2 跳），3 个敌人时受伤的也是 2 个（两跳都命中）。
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
                // 8 帧 = 7 发（第 0 帧冷却未满不开火），每发最多 2 跳；
                // 旧上限 3 跳时会伤到第 3 个，1 跳时只伤到 1 个
                RunFrames(world, 8);
                Assert.Equal(2, CountDamaged(world, enemies));
            }
        }

        [Fact]
        public void ChainShotStillChainsToSecondHop()
        {
            var (world, enemies) = BuildScenario(3);
            using (world)
            {
                // 只有 3 个敌人在射程内时，两跳都应命中：上限不能把第 2 跳也砍掉
                RunFrames(world, 8);
                Assert.Equal(2, CountDamaged(world, enemies));
            }
        }
    }
}
