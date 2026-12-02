using BattleSystemECS.Tests.Infrastructure;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>
    /// Invariants for FrameScheduler and the game tick lifecycle.
    /// 复用 BattleTestBase 的 Store / Renderer / Config 与实体工厂，
    /// 避免手工构造组件存储、渲染器与游戏配置。
    /// </summary>
    public class FrameSchedulerTests : BattleTestBase
    {
        [Fact]
        public void TickGameTurn_SpawnsEnemies()
        {
            Player(p => { p.X = 5f; p.Y = 0f; p.Health = 200f; });

            // 测试显式注入波次总数：生产 Update 每帧固定批量生成 5 个，
            // 注入 5 正好一批，期望值完全由注入数据推导。
            var waveConfig = Config.Levels[0].Waves[0];
            waveConfig.EnemyCount = 5;
            int expectedSpawned = waveConfig.GetTotalEnemyCount();

            var waveSpawning = new WaveSpawningSystem(Store, Renderer, Config);
            var scheduler = new FrameScheduler(Store, Config);
            scheduler.Spawning.WaveSpawning = waveSpawning;
            scheduler.SealGraphComposition();

            scheduler.TickGameTurn(1f, 0);

            Assert.Equal(expectedSpawned, Store.GetActiveEnemyCount());
            Assert.Equal(expectedSpawned, waveSpawning.GetTotalEnemiesSpawned());
        }

    }
}
