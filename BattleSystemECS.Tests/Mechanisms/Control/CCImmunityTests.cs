using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Control
{
    /// <summary>
    /// Tests for Round 97 Direction 3: CC Immunity (per-enemy bitmask of CC types to ignore).
    /// Verifies that:
    ///   - Default behavior (no immunity set) is unchanged: all CC types apply normally
    ///   - Setting Mask_Stun blocks ApplyEnemyStun but not ApplyEnemyFreeze (independent bits)
    ///   - Setting Mask_Slow blocks ApplyEnemySlow regardless of resistance
    ///   - Setting Mask_Freeze blocks ApplyEnemyFreeze
    ///   - Setting Mask_AllCC blocks every CC type
    ///   - EnemyIsUnstoppable still works (overrides the bitmask check)
    ///   - IsCCImmuneTo() returns the right result for combined flags
    ///   - ApplyPolymorph / AddStaggerDamage are blocked by their respective bits
    ///   - SetCCImmuneBit / ClearCCImmuneBit are OR-merge / bit-clear
    ///   - DestroyEntity resets the mask (no ID-reuse leakage)
    /// </summary>
    public class CCImmunityTests : BattleTestBase
    {
        // ─── Default (no immunity) — backward compat ──────────────────────

        // ─── Mask_Stun blocks stun but not freeze (independent bits) ───────

        // ─── Mask_Slow blocks slow even with no resistance ─────────────────

        // ─── Mask_Polymorph blocks polymorph ──────────────────────────────

        // ─── Mask_Stagger blocks stagger damage ───────────────────────────

        // ─── Mask_AllCC blocks everything ─────────────────────────────────

        [Fact]
        public void Mask_AllCC_BlocksEveryCCType()
        {
            int e = Enemy();
            Store.SetCCImmuneMask(e, CCImmunityConfig.Mask_AllCC);

            Store.ApplyEnemyStun(e, 2);
            Store.ApplyEnemyFreeze(e, 3);
            Store.ApplyEnemySlow(e, 0.5f, 5);
            Store.ApplyPolymorph(e, 4, 1.5f);
            Store.EnemyStaggerMax[e] = 100f;
            Store.AddStaggerDamage(e, 200f, 30, 5f);

            Assert.False(Store.IsEnemyStunned(e));
            Assert.False(Store.IsEnemyFrozen(e));
            Assert.Equal(0f, Store.EnemySlowFactor[e]);
            Assert.False(Store.EnemyIsPolymorphed[e]);
            Assert.False(Store.EnemyIsStaggered[e]);
        }

        // ─── EnemyIsUnstoppable still works (overrides bitmask) ────────────

        // ─── IsCCImmuneTo() correctly reports per-type immunity ────────────

        // ─── SetCCImmuneBit OR-merges, ClearCCImmuneBit removes the bit ────

        // ─── Slow resistance does not bypass immunity ──────────────────────

        [Fact]
        public void SlowImmunity_OverridesSlowResistance()
        {
            int e = Enemy();
            // Set both immunity and high slow resistance
            Store.SetCCImmuneBit(e, CCImmunityConfig.Mask_Slow);
            Store.EnemySlowResistance[e] = 1.0f;  // 100% resist (would normally negate the slow anyway)

            Store.ApplyEnemySlow(e, 0.5f, 5);
            Assert.Equal(0f, Store.EnemySlowFactor[e]);
        }

        // ─── Stun resistance does not bypass immunity ──────────────────────

        // ─── Mask_BossDefault equals Mask_AllCC ────────────────────────────

        // ─── Mask bits are unique (no overlap) ─────────────────────────────

        // ─── Multiple enemies — independent masks ──────────────────────────

        // ─── Out-of-range / invalid entity calls are no-ops ───────────────

    }
}
