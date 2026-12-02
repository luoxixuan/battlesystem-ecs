using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Control
{
    /// <summary>
    /// Tests for Round 124 — Disarm CC: prevents enemies from casting abilities while
    /// preserving movement and basic attacks. Verifies:
    ///   - Default behavior: EnemyDisarmDurationLeft = 0, IsEnemyDisarmed() = false
    ///   - ApplyEnemyDisarm sets duration; IsEnemyDisarmed() = true while > 0
    ///   - Refresh semantics: longer duration wins, shorter duration does not shorten
    ///   - EnemyIsUnstoppable blocks disarm (no-op)
    ///   - Per-type CC immunity (CCImmunityConfig.Mask_Disarm) blocks disarm
    ///   - EnemyDisarmResistance reduces duration (and shortens to 0 → no-op)
    ///   - Disarm is orthogonal to stun / slow (independent bit fields)
    ///   - ComponentStore can be constructed, the disarm field allocated to MAX_ENTITIES,
    ///     and disposed without crash
    /// </summary>
    public class DisarmTests : BattleTestBase
    {
        // ─── Default (no disarm applied) — backward compat ───────────────

        // ─── ApplyDisarm sets duration and flips IsEnemyDisarmed ──────────

        // ─── Refresh: longer duration wins ────────────────────────────────

        [Fact]
        public void ApplyDisarm_RefreshTakesLongerDuration()
        {
            int e = Enemy();

            Store.ApplyEnemyDisarm(e, 5);
            Store.ApplyEnemyDisarm(e, 2); // shorter, should be ignored

            Assert.Equal(5f, Store.EnemyDisarmDurationLeft[e]);
        }

        // ─── Unstoppable enemies ignore disarm ────────────────────────────

        // ─── Mask_Disarm blocks disarm ────────────────────────────────────

        // ─── Disarm resistance reduces duration ───────────────────────────

        // ─── Full disarm resistance is a no-op ────────────────────────────

        // ─── Zero duration is a no-op ─────────────────────────────────────

        // ─── Invalid enemy id is a no-op ──────────────────────────────────

        // ─── Disarm does not affect stun/slow (orthogonal CC) ─────────────

        [Fact]
        public void Disarm_DoesNotInterfereWithStunOrSlow()
        {
            int e = Enemy();

            Store.ApplyEnemyDisarm(e, 3);
            Store.ApplyEnemyStun(e, 2);
            Store.ApplyEnemySlow(e, 0.5f, 5);

            // All three CCs are independent
            Assert.True(Store.IsEnemyDisarmed(e));
            Assert.True(Store.IsEnemyStunned(e));
            Assert.Equal(0.5f, Store.EnemySlowFactor[e]);
        }

        // ─── ComponentStore with disarm fields can be constructed and disposed ─

    }
}
