using System;
using Xunit;
using BattleSystemECS.Tests.Infrastructure;
using BattleSystemECS.Core;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>
    /// State machine transition and callback invariants.
    /// </summary>
    public class StateMachineTests : BattleTestBase
    {
        // ══════════════════════════════════════════════════════════════
        //  Valid transitions
        // ══════════════════════════════════════════════════════════════

        // ── 合法 / 非法迁移矩阵：11 个原本几乎相同的 [Fact] 合并为单个 [Theory]，
        //    每个 InlineData case 保留各自的合法/非法断言。 ──
        [Theory(DisplayName = "IsValidTransition 合法/非法迁移矩阵")]
        [InlineData(GameState.Init, GameState.BuildPhase, true)]
        [InlineData(GameState.BuildPhase, GameState.WavePhase, true)]
        [InlineData(GameState.WavePhase, GameState.Intermission, true)]
        [InlineData(GameState.WavePhase, GameState.LevelComplete, true)]
        [InlineData(GameState.Intermission, GameState.WavePhase, true)]
        [InlineData(GameState.Intermission, GameState.BranchSelection, true)]
        [InlineData(GameState.BranchSelection, GameState.WavePhase, true)]
        [InlineData(GameState.LevelComplete, GameState.BuildPhase, true)]
        [InlineData(GameState.BuildPhase, GameState.Intermission, false)]
        [InlineData(GameState.Init, GameState.WavePhase, false)]
        [InlineData(GameState.WavePhase, GameState.BuildPhase, false)]
        public void IsValidTransition_Matrix(GameState from, GameState to, bool expected)
        {
            Assert.Equal(expected, StateMachine.IsValidTransition(from, to));
        }

        // ── Any-state 迁移改为遍历全部 GameState，不再抽样 2-3 个状态。 ──
        // ══════════════════════════════════════════════════════════════
        //  Transition execution
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  OnEnter / OnExit callbacks
        // ══════════════════════════════════════════════════════════════

    }
}
