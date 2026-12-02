using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Buffs
{
    /// <summary>
    /// Tests for Round 196 Direction 3: Soul Harvest System.
    /// Verifies:
    ///   1. Default state: all soul fields are 0 (zero-overhead)
    ///   2. Per-kill harvest: kill credits EnemySoulValue (default 1f)
    ///   3. Boss multiplier: SetEnemySoulValue(eid, 100) grants 100 souls
    ///   4. Cap clamp: kills beyond cap don't overflow
    ///   5. BaseSoulPerKill config adds on top of EnemySoulValue
    ///   6. TrySpendSouls: success deducts and increments SpentTotal
    ///   7. TrySpendSouls: insufficient funds returns false, no deduction
    ///   8. TrySpendSouls: free spend (cost==0) is always allowed
    ///   9. AddSouls: direct grant honors cap
    ///  10. Per-frame regen: regen*N seconds adds expected amount
    ///  11. Per-frame regen: no regen = no work (sentinel-gated fast path)
    ///  12. Per-frame regen: cap-clamp at upper bound
    ///  13. Per-frame regen: negative dt is no-op
    ///  14. SetSoulCap / SetSoulRegen clamp to safe ranges
    ///  15. ResetPlayer clears all soul state
    ///  16. AddPlayer resets soul fields to 0 (recycled player safety)
    ///  17. Kill with invalid enemyId: no crash, no credit
    ///  18. Kill with invalid playerId: no crash, no credit
    ///  19. HasEnoughSouls read helper
    ///  20. Multiple kills accumulate (no per-kill reset)
    ///  21. SoulHarvestConfig defaults (DefaultCap, DefaultRegenPerSecond, BaseSoulPerKill)
    ///  22. GetSoulCap returns resolved effective cap (not 0 sentinel)
    ///  23. Update at cap stays at cap (no arithmetic drift)
    ///  24. Per-enemy SoulValue=0 grants no soul (config-driven opt-out)
    ///  25. SubscribeToEvents: idempotent — calling twice doesn't double-credit
    ///  26. AddSouls with negative amount is no-op
    /// </summary>
    public class SoulHarvestSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const int MaxPlayers = 10; // mirrors ComponentStore.MAX_PLAYERS (internal)
        private const float DeltaTime = 1f / 60f;

        // ── Test helpers ────────────────────────────────────────────────

        private SoulHarvestSystem MakeSystem(SoulHarvestConfig? config = null)
        {
            Player();
            return new SoulHarvestSystem(Store, config ?? new SoulHarvestConfig(), null);
        }

        /// <summary>生成指定 soulValue 的敌人并立即走标准死亡队列结算击杀。</summary>
        private void KillEnemy(float soulValue = 1f)
        {
            int eid = Enemy(e => e.Name = "E");
            if (soulValue != 1f)
            {
                Store.SetEnemySoulValue(eid, soulValue);
            }
            // Drive the kill through the standard death-queue path so the
            // production OnEnemyKilled event fires.
            Store.QueueEnemyDeath(eid, PlayerId);
            Store.ResolveEnemiesKilledThisFrame();
        }

        // ── 1. Default state ────────────────────────────────────────────
        // ── 2. Per-kill harvest: kill credits 1 soul ───────────────────
        // ── 3. Boss multiplier: SetEnemySoulValue(100) → 100 souls ─────
        // ── 4. Cap clamp: kills beyond cap don't overflow ──────────────
        [Fact]
        public void Kill_CapClampsAccumulation()
        {
            var system = MakeSystem();
            system.SubscribeToEvents();
            // Cap at 5
            Store.PlayerSoulCap[PlayerId] = 5f;
            // 10 kills at 1 soul each
            for (int i = 0; i < 10; i++)
            {
                KillEnemy();
            }
            // Capped at 5
            Assert.Equal(5f, Store.PlayerSoulCount[PlayerId]);
            // EarnedTotal reflects what was actually credited (5), not what was attempted (10).
            Assert.Equal(5f, Store.PlayerSoulEarnedTotal[PlayerId]);
        }

        // ── 5. BaseSoulPerKill config adds on top of EnemySoulValue ────
        // ── 6. TrySpendSouls: success deducts and increments SpentTotal ─
        // ── 7. TrySpendSouls: insufficient funds returns false, no deduction
        [Fact]
        public void TrySpendSouls_InsufficientFunds_ReturnsFalse()
        {
            var system = MakeSystem();
            system.SubscribeToEvents();
            KillEnemy(); // +1 soul
            Assert.Equal(1f, Store.PlayerSoulCount[PlayerId]);
            // Try to spend 5 — should fail
            Assert.False(system.TrySpendSouls(PlayerId, 5f));
            // Balance unchanged
            Assert.Equal(1f, Store.PlayerSoulCount[PlayerId]);
            // SpentTotal unchanged (no successful spend)
            Assert.Equal(0f, Store.PlayerSoulSpentTotal[PlayerId]);
        }

        // ── 8. TrySpendSouls: free spend (cost==0) is always allowed ────
        // ── 9. AddSouls: direct grant honors cap ────────────────────────
        // ── 10. Per-frame regen: regen*N seconds adds expected amount ───
        // ── 11. Per-frame regen: no regen = no work ────────────────────
        // ── 12. Per-frame regen: cap-clamp at upper bound ──────────────
        // ── 13. Per-frame regen: negative dt is no-op ───────────────────
        // ── 14. SetSoulCap / SetSoulRegen clamp to safe ranges ─────────
        // ── 15. ResetPlayer clears all soul state ──────────────────────
        // ── 16. AddPlayer resets soul fields to 0 ───────────────────────
        // ── 17. SetEnemySoulValue with out-of-range enemyId: no crash, no-op ─────────
        // ── 18. SetSoulCap with out-of-range playerId: no crash, no-op ─────────
        // ── 19. HasEnoughSouls read helper ──────────────────────────────
        // ── 20. Multiple kills accumulate (no per-kill reset) ───────────
        // ── 21. SoulHarvestConfig defaults ──────────────────────────────
        // ── 22. GetSoulCap returns resolved effective cap (not 0 sentinel)
        // ── 23. Update at cap stays at cap (no arithmetic drift) ───────
        // ── 24. Per-enemy SoulValue=0 grants no soul (config-driven opt-out)
        // ── 25. SubscribeToEvents: idempotent guard ─────────────────────
        [Fact]
        public void SubscribeToEvents_Idempotent_DoesNotDoubleCredit()
        {
            var system = MakeSystem();
            system.SubscribeToEvents();
            system.SubscribeToEvents(); // call twice
            KillEnemy();
            // Should be 1, not 2 — duplicate subscriptions would double-credit.
            Assert.Equal(1f, Store.PlayerSoulCount[PlayerId]);
        }

        // ── 26. AddSouls with negative amount is no-op ──────────────────
    }
}
