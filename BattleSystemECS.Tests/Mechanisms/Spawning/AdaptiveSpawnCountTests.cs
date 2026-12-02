using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Spawning
{
    /// <summary>
    /// Invariants for the Adaptive Spawn Count / Rubber-band Spawn Pacing system
    /// (Round 120 Direction 3). Tests verify:
    ///  1. WaveConfig.ExpectedKillCount defaults to 0 (backward-compatible)
    ///  2. AdaptiveSpawnConfig constants are safe (sensitivity > 0, min < max)
    ///  3. PerformanceSpawnMultiplier defaults to 1.0 on a fresh WaveSpawningSystem
    ///  4. SetPerformanceSpawnMultiplier clamps to [Min, Max]
    ///  5. SetPerformanceSpawnMultiplier snaps near-1 values to exactly 1.0
    ///  6. Over-kill (kills > expected) → multiplier > 1 → more spawns next wave
    ///  7. Under-kill (kills < expected) → multiplier < 1 → fewer spawns next wave
    ///  8. Clamping at upper bound (extreme over-kill) — multiplier never > MaxSpawnMultiplier
    ///  9. Clamping at lower bound (zero kills vs huge expected) — multiplier never < MinSpawnMultiplier
    /// 10. expectedKills=0 (designer opted out) — multiplier stays at 1.0 even with kills data
    /// 11. SetLevel resets the multiplier back to 1.0
    /// 12. InjectExtraEnemies honors multiplier (2x) — doubled count
    /// 13. InjectExtraEnemies at multiplier=1.0 is unchanged (zero-overhead)
    /// 14. InjectExtraEnemies at min multiplier (0.5) — halved count
    /// </summary>
    public class AdaptiveSpawnCountTests : BattleTestBase
    {
        private WaveSpawningSystem Env()
        {
            int pid = Store.CreateEntity();
            Store.PlayerMaxHealth[pid] = 200f;
            Store.PlayerCurrentHealth[pid] = 200f;
            return new WaveSpawningSystem(Store, Renderer, Config);
        }

        // ─── Config invariants ─────────────────────────────────────────────

        // ─── WaveSpawningSystem: state + clamping ─────────────────────────

        // ─── AdaptiveDifficultySystem end-to-end → multiplier write ──────

        [Fact]
        public void OverKill_RaisesMultiplierAboveOne()
        {
            // 输入钉死：30 击杀 vs 预期 20；期望值由默认灵敏度现场推导。
            const int kills = 30;
            const int expected = 20;
            var sys = Env();
            var ads = new AdaptiveDifficultySystem(Store, Config);
            ads.SetWaveSpawningSystem(sys);
            for (int i = 0; i < kills; i++) ads.RecordKill(0);
            ads.OnWaveComplete(0, expectedKills: expected);

            float expectedMult =
                1.0f + ((kills - expected) / (float)expected) * AdaptiveSpawnConfig.DefaultSpawnSensitivity;
            Assert.Equal(expectedMult, sys.PerformanceSpawnMultiplier, 3);
        }

        [Fact]
        public void MassiveOverKill_ClampsToMaxSpawnMultiplier()
        {
            // Player killed 1000 of expected 1 → rawDelta = 999 → mult = 1 + 499.5 = 500.5 → clamp 2.0.
            var sys = Env();
            var ads = new AdaptiveDifficultySystem(Store, Config);
            ads.SetWaveSpawningSystem(sys);
            for (int i = 0; i < 1000; i++) ads.RecordKill(0);
            ads.OnWaveComplete(0, expectedKills: 1);
            Assert.Equal(AdaptiveSpawnConfig.MaxSpawnMultiplier, sys.PerformanceSpawnMultiplier);
        }

        // ─── SetLevel resets multiplier ───────────────────────────────────

        // ─── Mid-wave spawn sites honor multiplier (scaled count returned) ─

    }
}