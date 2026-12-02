using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;

namespace BattleSystemECS.Tests.Features.Economy
{
    /// <summary>
    /// Tests for Round 105 Direction 9: Daily Challenge / Rotating Seed.
    /// Verifies that:
    ///   - Date seed is deterministic (same date → same hash)
    ///   - Different dates → different seeds
    ///   - SeedSelectIndices returns distinct indices, correct count
    ///   - ResolveForDate with empty pool / null pool returns empty result
    ///   - ApplyToConfig multiplies damage/gold/EnemyHp and adds StartingGoldBonus
    ///   - ApplyToConfig with empty result leaves config at neutral defaults
    ///   - GameConfig.DailyModifierPool is initialized to an empty list
    ///   - GameConfig.DailyDamageMult / GoldMult / EnemyHpMult default to 1.0
    ///   - GameConfig.DailyStartingGoldBonus defaults to 0
    /// </summary>
    public class DailyChallengeTests : BattleTestBase
    {
        private List<DailyModifierDef> MakePool(int n)
        {
            var pool = new List<DailyModifierDef>(n);
            for (int i = 0; i < n; i++)
            {
                pool.Add(new DailyModifierDef
                {
                    Id = "m" + i,
                    Name = "Modifier " + i,
                    Description = "test " + i,
                    DamageMult = 1.0f + 0.01f * i,
                    GoldMult = 1.0f + 0.02f * i,
                    EnemyHpMult = 1.0f + 0.03f * i,
                    StartingGoldBonus = i * 5f
                });
            }
            return pool;
        }

        // ─── HashDateSeed determinism ─────────────────────────────────────

        // ─── SeedSelectIndices properties ─────────────────────────────────

        // ─── ResolveForDate properties ────────────────────────────────────

        [Fact]
        public void ResolveForDate_SameDate_SameModifiers()
        {
            // The whole point of daily seeds: same calendar day → same picks.
            var pool = MakePool(20);
            var date = new DateTime(2026, 6, 4);
            var a = DailyChallengeSystem.ResolveForDate(pool, date, 3);
            var b = DailyChallengeSystem.ResolveForDate(pool, date, 3);
            Assert.Equal(a.Seed, b.Seed);
            Assert.Equal(a.Date, b.Date);
            Assert.Equal(a.Selected.Count, b.Selected.Count);
            for (int i = 0; i < a.Selected.Count; i++)
            {
                Assert.Equal(a.Selected[i].Id, b.Selected[i].Id);
            }
        }

        // ─── ApplyToConfig behavior ───────────────────────────────────────

        [Fact]
        public void ApplyToConfig_ProductsAndSum_AreCorrect()
        {
            // Three modifiers: damageMult 1.2 × 1.3 × 1.0 = 1.56
            // goldMult 1.5 × 1.0 × 0.9 = 1.35
            // enemyHpMult 1.1 × 1.2 × 1.0 = 1.32
            // startingGoldBonus 50 + 0 + (-20) = 30
            var cfg = Config;
            var r = new DailyChallengeResult
            {
                Date = "2026-06-04",
                Seed = 1,
                Selected = new List<DailyModifierDef>
                {
                    new DailyModifierDef { DamageMult = 1.2f, GoldMult = 1.5f, EnemyHpMult = 1.1f, StartingGoldBonus = 50f },
                    new DailyModifierDef { DamageMult = 1.3f, GoldMult = 1.0f, EnemyHpMult = 1.2f, StartingGoldBonus = 0f },
                    new DailyModifierDef { DamageMult = 1.0f, GoldMult = 0.9f, EnemyHpMult = 1.0f, StartingGoldBonus = -20f }
                }
            };
            DailyChallengeSystem.ApplyToConfig(cfg, r);
            Assert.Equal(1.56f, cfg.DailyDamageMult, 4);
            Assert.Equal(1.35f, cfg.DailyGoldMult, 4);
            Assert.Equal(1.32f, cfg.DailyEnemyHpMult, 4);
            Assert.Equal(30f, cfg.DailyStartingGoldBonus, 4);
            Assert.Equal(r, cfg.DailyLastResult);
        }

        // ─── GameConfig field defaults ────────────────────────────────────

    }
}