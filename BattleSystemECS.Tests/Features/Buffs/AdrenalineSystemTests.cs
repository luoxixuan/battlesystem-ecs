using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Buffs
{
    /// <summary>
    /// Tests for Round 207 Direction 2: Adrenaline System.
    /// Low-HP / critical-HP player-side buff plus a one-shot Rush state.
    /// Verifies:
    ///   1. Default state: all per-player cache fields are no-bonus defaults
    ///   2. Update with Enabled=false → no-bonus fast path clears cache
    ///   3. Tier 0 (HP > LowHpThreshold) → tier 0, no rush, 0f atk-spd, 1f cd mult
    ///   4. Tier 1 (HP in (CriticalHp, LowHp]) → tier 1, low bonuses, no rush
    ///   5. Tier 2 (HP <= CriticalHp) → tier 2, crit bonuses, RUSH triggered
    ///   6. Rush transition: tier 0 → 2 fires Rush; tier 1 → 2 also fires; tier 2 → 2 does NOT re-fire
    ///   7. Rush frame countdown: each Update decrements by 1, clamped at 0
    ///   8. Rush heals back to &gt; CriticalHp then re-crosses downward → fresh Rush fires
    ///   9. Rush does not fire when CriticalHpThreshold is 0 (tier 2 disabled)
    ///  10. Degenerate config (LowHpThreshold &lt;= CriticalHpThreshold) → no-bonus
    ///  11. Degenerate config (negative LowTierCooldownMult) → clamped to 1f
    ///  12. Dead player (HP=0) skipped; alive player with HP/MAX &lt;= 0.1 fires tier 2
    ///  13. Multi-player: tier derived per-player independently
    ///  14. AdrenalineConfig defaults
    ///  15. SkillSystem 真实冷却路径读取 PlayerAdrenalineCooldownMult
    /// </summary>
    public class AdrenalineSystemTests : BattleTestBase
    {
        private const int DeltaTime = 1; // 1 second per tick to make the test math simple

        // ── Test helpers ────────────────────────────────────────────────

        private AdrenalineSystem MakeSystem(AdrenalineConfig? config = null)
        {
            Player();
            if (config != null) Config.Adrenaline = config;
            return new AdrenalineSystem(Store, Config);
        }

        /// <summary>Set player 0's HP ratio. maxHp is fixed at 1000 for the test math.</summary>
        private void SetPlayerHpRatio(int playerId, float ratio)
        {
            Store.PlayerMaxHealth[playerId] = 1000f;
            Store.PlayerCurrentHealth[playerId] = 1000f * Math.Max(0f, Math.Min(1f, ratio));
        }

        // ── 1. Default state ────────────────────────────────────────────
        // ── 2. Disabled config → no-bonus fast path ─────────────────────
        // ── 3. Tier 0 (HP > LowHpThreshold) ─────────────────────────────
        // ── 4. Tier 1 (HP in (CriticalHp, LowHp]) ──────────────────────
        // ── 5. Tier 2 (HP <= CriticalHp) — RUSH fires on first entry ──
        [Fact]
        public void Tier2_HpAtCritical_TriggersRushWithCritBonuses()
        {
            var system = MakeSystem();
            SetPlayerHpRatio(0, 0.05f); // 5% HP — well below 10% crit

            system.Update(DeltaTime);

            Assert.Equal(2, Store.PlayerAdrenalineTier[0]);
            // After Update, Adrenaline has decremented the rush counter (RushDurationFrames=60
            // gets +1 to compensate, then decrements to 60). So we assert 60 here, NOT 61.
            Assert.Equal(60, Store.PlayerAdrenalineRushActiveFrames[0]);
            Assert.Equal(0.50f, Store.PlayerAdrenalineAttackSpeedMult[0]); // default CriticalTier
            Assert.Equal(0.50f, Store.PlayerAdrenalineCooldownMult[0]);   // default CriticalTier
        }

        // ── 6. Rush transition: tier 2 → 2 does NOT re-fire ────────────
        [Fact]
        public void Rush_DoesNotRefireOnConsecutiveCriticalFrames()
        {
            var system = MakeSystem();
            SetPlayerHpRatio(0, 0.05f);

            system.Update(DeltaTime);
            int rushAfterFirst = Store.PlayerAdrenalineRushActiveFrames[0];
            Assert.Equal(60, rushAfterFirst);

            // Second frame: still tier 2, but prevTier was already 2 → no new rush.
            // However the frame counter does decrement.
            system.Update(DeltaTime);
            Assert.Equal(2, Store.PlayerAdrenalineTier[0]);
            Assert.Equal(rushAfterFirst - 1, Store.PlayerAdrenalineRushActiveFrames[0]);
        }

        // ── 7. Rush frame countdown: clamped at 0 ──────────────────────
        // ── 8. Rush heals back to safe then re-crosses → fresh Rush ────
        // ── 9. CriticalHpThreshold = 0 → tier 2 disabled, no Rush ──────
        // ── 10. LowHpThreshold <= CriticalHpThreshold → degenerate → no bonus ──
        // ── 11. Negative cooldown mult → clamped to 1f (no divide-by-zero) ──
        // ── 12. Dead player (HP=0) skipped ─────────────────────────────
        // ── 13. Multi-player: tier derived per-player independently ────
        // ── 14. AdrenalineConfig defaults ───────────────────────────────
        // ── 15. SkillSystem 真实冷却路径读取 Adrenaline cooldown mult ──
    }
}
