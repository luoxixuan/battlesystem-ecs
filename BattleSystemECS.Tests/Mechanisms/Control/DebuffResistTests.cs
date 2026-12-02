using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Control
{
    /// <summary>
    /// Tests for Round 141 Direction 8 — Debuff Decay Resistance (EnemyDebuffResistMult):
    /// a per-enemy uniform duration scaler (0-1) applied to all debuff durations
    /// (root / disarm / polymorph / slow). Boss enemies get 0.5 → debuffs last 50% of base.
    /// </summary>
    public class DebuffResistTests : BattleTestBase
    {
        // ─── Default (no resist configured) — backward compat ───────────────

        // ─── Pure helper: ApplyDebuffResistToDuration ───────────────────────

        // ─── ApplyEnemyDisarm with resist ──────────────────────────────────

        [Fact]
        public void Disarm_ResistCombinesWithDisarmResistance()
        {
            int e = Enemy();
            Store.EnemyDisarmResistance[e] = 0.5f;  // first reduce by 50% (10 → 5)
            Store.EnemyDebuffResistMult[e] = 0.5f;   // then reduce by 50% (5 → 2)
            Store.ApplyEnemyDisarm(e, 10);
            Assert.Equal(2f, Store.EnemyDisarmDurationLeft[e]);
        }

        // ─── ApplyEnemyRoot with resist ────────────────────────────────────

        // ─── ApplyPolymorph with resist ────────────────────────────────────

        // ─── ApplySlow with resist (duration only, factor unaffected) ──────

    }
}
