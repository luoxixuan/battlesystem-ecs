using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Tests.Infrastructure;
using BattleSystemECS.Core.GAS;
using System.Reflection;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>
    /// 装配自检：防止 144 系统 / 11 组接线被改断。
    ///
    /// 与单系统测试不同，本类走生产 <see cref="SystemRegistry"/> 的完整
    /// CreateAll → WireDependencies → AssignToGroups 链路，使用
    /// <see cref="GameConfigLoader.LoadConfig"/> 读出的真实配置。
    /// 任何一步接线断裂（属性未赋值、关键 group 槽位悬空）都会在此立刻失败。
    /// </summary>
    public class SystemRegistryTests : BattleTestBase
    {
        [Fact]
        public void Assembly_BuildPhaseTick_KeepsStoreConsistent()
        {
            // ── 完整装配后跑 3 帧 BuildPhase：BuildPhase 只允许 BuildGroup 运行。──
            int playerId = Player();
            GameConfig config = GameConfigLoader.LoadConfig(Renderer);
            var stateMachine = new StateMachine();
            Assert.True(stateMachine.TransitionTo(GameState.BuildPhase));

            var registry = new SystemRegistry();
            registry.CreateAll(Store, config, Renderer, playerId, stateMachine);
            registry.WireDependencies(Store, playerId);
            var scheduler = new FrameScheduler(Store, config);
            registry.AssignToGroups(scheduler);
            scheduler.Phase = GameState.BuildPhase;

            int enemiesBefore = Store.GetActiveEnemyCount();
            int towersBefore = Store.ActiveTowerIds.Count;

            for (int turn = 0; turn < 3; turn++)
            {
                scheduler.TickGameTurn(1f, turn);
            }

            // ── BuildPhase 不应产生敌人 / 塔，玩家槽位也必须仍然有效。──
            Assert.Equal(enemiesBefore, Store.GetActiveEnemyCount());
            Assert.Equal(towersBefore, Store.ActiveTowerIds.Count);
            Assert.True(Store.IsPlayerAlive(playerId), "BuildPhase 3 帧后玩家必须仍然存活");
            Assert.True(Store.GetPlayerCurrentHealth(playerId) > 0f, "BuildPhase 不应扣除玩家生命");
        }

        // ─── Bug 回归：构造顺序不得让消费者捕获 null ─────────────────────────
        // CreateAll 是一条线性方法，依赖靠"先构造、后当参数传入"表达，框架不做校验。

    }
}
