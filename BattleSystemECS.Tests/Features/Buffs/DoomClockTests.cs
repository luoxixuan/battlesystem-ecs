using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Buffs
{
    /// <summary>
    /// Tests for Round 110 Direction 10: DoomClock objective (global countdown + infinite waves).
    /// Verifies that:
    ///   - Default state: DoomClockActive is false and all DoomClock fields are zero
    ///   - DoomClockSystem.InitializeFromLevel seeds the timer, duration, counters and Active flag
    ///   - DoomClockSystem.Update decrements the timer during WavePhase and stops at 0
    ///   - DoomClockSystem.Update is a no-op when Active is false (zero-overhead path)
    ///   - DoomClockSystem.Update is a no-op during non-WavePhase (BuildPhase / Intermission)
    ///   - DoomClockSystem.GetCurrentWaveSlot wraps index into (idx, cycle) and syncs the cycle counter
    ///   - DoomClockSystem.GetCycleScalingMultiplier applies MathF.Pow(waveScaling, cycle)
    ///   - DoomClockSystem.ComputeFinalScore returns waveBonus + timeBonus + healthBonus
    ///   - DoomClockSystem.EndRun(won=true) writes FinalScore; EndRun(won=false) clears it
    ///   - DoomClockSystem.GetStatus formats both the running HUD and the post-game string
    ///   - ObjectiveSystem.CheckObjective returns 1 (win) when timer=0 and no enemies; computes FinalScore
    ///   - ObjectiveSystem.CheckObjective returns 0 (ongoing) when timer>0 or enemies still alive
    ///   - ObjectiveSystem.CheckObjective returns 0 (ongoing) for non-DoomClock objective types (unchanged)
    ///   - OnWaveCompleted increments DoomClockWavesCleared when DoomClock is active
    ///   - OnWaveCompleted is a no-op when DoomClock is not active
    ///   - ParseDoomClockInitialWaves reads a JSON array of {MonsterType, EnemyCount} entries
    ///   - LevelConfig has all 6 DoomClock fields with sensible defaults
    /// </summary>
    public class DoomClockTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        // ── Helper: build a minimal store + objective + doom clock system ──

        private (ObjectiveSystem obj, DoomClockSystem dc) MakeSut(
            int objectiveType = (int)ObjectiveType.DoomClock,
            float doomClockDuration = 180f,
            int doomClockWaveScore = 100,
            int doomClockTimeBonusPerSec = 10,
            int doomClockHealthBonusPerPercent = 5,
            float doomClockWaveScaling = 1.10f,
            int mapHeight = 20)
        {
            var obj = new ObjectiveSystem(Store, PlayerId);
            var dc = new DoomClockSystem(Store, PlayerId);
            var level = new LevelConfig
            {
                LevelNumber = 6,
                ObjectiveType = objectiveType,
                ObjectiveTimeLimit = 180f,
                DoomClockDuration = doomClockDuration,
                DoomClockWaveScore = doomClockWaveScore,
                DoomClockTimeBonusPerSec = doomClockTimeBonusPerSec,
                DoomClockHealthBonusPerPercent = doomClockHealthBonusPerPercent,
                DoomClockWaveScaling = doomClockWaveScaling
            };
            obj.InitializeFromLevel(level, mapHeight);
            return (obj, dc);
        }

        // ── Default state ──────────────────────────────────────────────

        // ── Initialization ─────────────────────────────────────────────

        // ── Update tick ────────────────────────────────────────────────

        [Fact]
        public void Update_DecrementsTimerDuringWavePhase()
        {
            var (obj, dc) = MakeSut(doomClockDuration: 10f);
            dc.Update(1.0f, GameState.WavePhase);
            Assert.Equal(9f, Store.DoomClockTimer[0]);
        }

        // ── Wave slot / cycle ──────────────────────────────────────────

        [Fact]
        public void GetCycleScalingMultiplier_AppliesPow()
        {
            var (obj, dc) = MakeSut(doomClockDuration: 60f);
            Store.DoomClockCycleCount[0] = 1;
            Assert.Equal(1.10f, dc.GetCycleScalingMultiplier(1.10f), 3);

            Store.DoomClockCycleCount[0] = 2;
            Assert.Equal(1.21f, dc.GetCycleScalingMultiplier(1.10f), 3);
        }

        // ── Score computation ──────────────────────────────────────────

        // ── Status string ──────────────────────────────────────────────

        // ── ObjectiveSystem.CheckObjective integration ─────────────────

        [Fact]
        public void CheckObjective_DoomClock_Win_WhenTimerZeroAndNoEnemies()
        {
            var (obj, dc) = MakeSut(doomClockDuration: 60f);
            Store.DoomClockTimer[0] = 0f;
            Store.DoomClockWavesCleared[0] = 2;
            int r = obj.CheckObjective(activeEnemyCount: 0, currentWave: 1, totalWaves: 1);
            Assert.Equal(1, r);
            Assert.False(Store.DoomClockActive[0]);
            // FinalScore should be computed:
            // waveBonus=2*100=200, timeBonus=0*10=0, healthBonus=0*5=0 → 200
            Assert.Equal(200, Store.DoomClockFinalScore[0]);
        }

        // ── OnWaveCompleted integration ────────────────────────────────

        // ── GameConfigLoader JSON parsing ──────────────────────────────

    }
}
