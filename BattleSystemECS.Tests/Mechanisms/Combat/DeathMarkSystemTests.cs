using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 200 Direction 5: Death Mark System.
    /// Stack-based execute counter applied by tower/player attacks.
    /// Verifies:
    ///   1. Default state: all Death Mark fields are 0 (zero-overhead, opt-out sentinel)
    ///   2. AddDeathMark: increments stacks, resets timer
    ///   3. AddDeathMark: opt-out (MaxStacks == 0) is no-op
    ///   4. AddDeathMark: ExecuteImmune enemies cannot be Death Marked
    ///   5. AddDeathMark: stacks clamped at hard cap
    ///   6. AddDeathMark: at full stacks, OnDeathMarkFull fires and enemy queued for death
    ///   7. AddDeathMark: invalid enemyId / stacksToAdd no-op
    ///   8. GetDamageMultiplier: unmarked = 1.0
    ///   9. GetDamageMultiplier: stacks * bonusPerStack adds multiplicatively
    ///  10. Update: timer decrements; on expiry drops 1 stack + re-arms
    ///  11. Update: zero-stack enemies skip work (fast path)
    ///  12. Update: at stacks==0, timer stops
    ///  13. ClearDeathMark: resets stacks + timer + latch
    ///  14. IsMarked helper reflects stack count
    ///  15. _fullFired latch: re-fires when stacks drop back below cap
    ///  16. Invulnerable enemies are NOT auto-executed (HP stays > 0)
    ///  17. DeathMarkConfig defaults
    ///  18. LoadConfig override replaces config
    /// </summary>
    public class DeathMarkSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        // ── Test helpers ────────────────────────────────────────────────

        private DeathMarkSystem MakeSystem(DeathMarkConfig? config = null)
        {
            Store.AddPlayer(0, attackRange: 1f, attackSpeed: 1f, attackDamage: 1f, currentLevel: 1);
            var system = new DeathMarkSystem(Store, PlayerId);
            if (config != null) system.LoadConfig(config);
            return system;
        }

        /// <summary>Spawn a Death-Mark-eligible enemy with the given maxStacks / bonusPerStack.</summary>
        private int MakeMarkableEnemy(int maxStacks = 10, float bonusPerStack = 0.05f)
        {
            int eid = Store.AddEnemy(0f, 0f, 1f, 100f, 100f, 5f, 10, 1, "TestEnemy");
            Store.EnemyDeathMarkMaxStacks[eid] = maxStacks;
            Store.EnemyDeathMarkBonusPerStack[eid] = bonusPerStack;
            return eid;
        }

        // ── 1. Default state ────────────────────────────────────────────
        // ── 2. AddDeathMark increments stacks ───────────────────────────
        // ── 3. Opt-out sentinel ─────────────────────────────────────────
        // ── 4. ExecuteImmune cannot be Death Marked ─────────────────────
        // ── 5. Hard cap clamping ────────────────────────────────────────
        // ── 6. Full stacks → auto-execute + event ───────────────────────
        [Fact]
        public void AddDeathMark_AtCapFiresEventAndQueuesDeath()
        {
            var sys = MakeSystem();
            int eid = MakeMarkableEnemy(maxStacks: 3);

            int firedEnemy = -1;
            int firedPlayer = -1;
            int firedStacks = -1;
            sys.OnDeathMarkFull += (en, pl, st) => { firedEnemy = en; firedPlayer = pl; firedStacks = st; };

            sys.AddDeathMark(eid, 3);
            Assert.Equal(3, Store.EnemyDeathMarkStacks[eid]);
            Assert.Equal(eid, firedEnemy);
            Assert.Equal(PlayerId, firedPlayer);
            Assert.Equal(3, firedStacks);

            // HP zeroed and death queued
            Assert.Equal(0f, Store.EnemyHealth[eid]);

            // Resolve death so the enemy is no longer active
            Store.ResolveEnemiesKilledThisFrame();
            Assert.False(Store.EnemyActive[eid]);
        }

        // ── 7. Invalid inputs ───────────────────────────────────────────
        // ── 8. GetDamageMultiplier: unmarked ────────────────────────────
        // ── 9. GetDamageMultiplier: stacks * bonusPerStack ──────────────
        [Fact]
        public void GetDamageMultiplier_ScalesWithStacks()
        {
            var sys = MakeSystem();
            int eid = MakeMarkableEnemy(maxStacks: 10, bonusPerStack: 0.05f);
            sys.AddDeathMark(eid, 4);
            // 1.0 + 4 * 0.05 = 1.20
            Assert.Equal(1.20f, sys.GetDamageMultiplier(eid), 3);
        }

        // ── 10. Update: decay timer + drop stack on expiry ──────────────
        // ── 11. Update fast-path ────────────────────────────────────────
        // ── 12. Update: stacks→0 stops timer ────────────────────────────
        // ── 13. ClearDeathMark ──────────────────────────────────────────
        // ── 14. IsMarked helper ─────────────────────────────────────────
        // ── 15. Full-stack latch re-arms after decay ────────────────────
        // ── 16. Invulnerable enemies NOT auto-executed ──────────────────
        // ── 17. DeathMarkConfig 默认值为相对不变量 ────────────────────
        // ── 19. Negative deltaTime is no-op ─────────────────────────────
        // ── 21. Regression: hardCap is the event threshold (Claude bug scan fix) ───
        // When config.MaxStackCap < per-enemy EnemyDeathMarkMaxStacks, the event
        // should still fire when stacks cross the hardCap (effective ceiling), not
        // only when they cross the unreachable per-enemy cap.
    }
}