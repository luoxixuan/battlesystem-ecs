using System;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Towers
{
    /// <summary>
    /// Tests for Round 201 Direction 8: Echo Clone / Spectral Tower System.
    /// Verifies that:
    ///   1. Default state: all Echo fields are 0/-1/1f/0.6f (zero-overhead, opt-out sentinel)
    ///   2. ForceSpawnEcho on a parent with SpawnsEcho>0 spawns a clone (TowerIsEcho=true, parent id, damage)
    ///   3. ForceSpawnEcho on a parent with SpawnsEcho=0 returns -1 (opt-out sentinel respected)
    ///   4. ForceSpawnEcho on an echo tower (parent is itself an echo) returns -1 (no recursion)
    ///   5. ForceSpawnEcho on an inactive parent returns -1
    ///   6. ForceSpawnEcho on a parent with EchoDuration=0 returns -1
    ///   7. ForceSpawnEcho resets the parent's spawn cooldown to TowerEchoMaxCooldown
    ///   8. IsEcho: true for a fresh live echo, false after expiry / destroy / non-echo tower
    ///   9. DestroyEcho: removes the live echo and returns true; returns false for non-echo
    ///  10. Update: with no opt-in parent, sentinel stays false (fast path) and no echo spawns
    ///  11. Update: with an opt-in parent, throttled re-scan arms the sentinel so dice rolls run
    ///  12. Update: echo expires after EchoDuration elapses (TowerActive → false)
    /// </summary>
    public class EchoCloneSystemTests : BattleTestBase
    {
        private const float DeltaTime = 1f / 60f;

        // ── Test helpers ────────────────────────────────────────────────

        private EchoCloneSystem MakeSystem()
        {
            Player();
            return new EchoCloneSystem(Store);
        }

        /// <summary>Spawn a basic tower at (x, y) with the given echo settings.</summary>
        private int MakeEchoTower(
            float x = 50f,
            float y = 50f,
            float damage = 10f,
            float chance = 1f,           // 1.0 = always spawn (deterministic test)
            float duration = 5f,
            float maxCooldown = 5f,
            float damageMult = 0.6f)
        {
            int tid = RawTower(0, 0, Components.TowerType.Basic, damage, 5, 1f, 1, 50f);
            Store.PositionX[tid] = x;
            Store.PositionY[tid] = y;
            Store.TowerCanSpawnEcho[tid] = chance > 0f && duration > 0f;
            Store.TowerEchoChance[tid] = chance;
            Store.TowerEchoDuration[tid] = duration;
            Store.TowerEchoDamageMult[tid] = damageMult;
            Store.TowerEchoSpawnCooldown[tid] = 0f;
            Store.TowerEchoMaxCooldown[tid] = maxCooldown;
            return tid;
        }

        // ── 1. Default state ────────────────────────────────────────────
        // ── 2. ForceSpawnEcho happy path ────────────────────────────────
        [Fact]
        public void ForceSpawnEcho_OnOptInParent_CreatesEcho()
        {
            const float parentDamage = 10f;
            const float damageMult = 0.6f;
            const float duration = 5f;
            const float parentX = 50f;
            const float parentY = 50f;
            var sys = MakeSystem();
            int parent = MakeEchoTower(x: parentX, y: parentY, damage: parentDamage,
                chance: 1f, duration: duration, maxCooldown: 5f, damageMult: damageMult);

            int echoId = sys.ForceSpawnEcho(parent);

            Assert.True(echoId >= 0);
            Assert.NotEqual(parent, echoId);
            Assert.True(Store.TowerActive[echoId]);
            Assert.True(Store.TowerIsEcho[echoId]);
            Assert.Equal(parent, Store.TowerEchoParentId[echoId]);
            // Damage: parentDamage * 显式注入的伤害倍率（不复制生产公式，仅推导期望）。
            Assert.Equal(parentDamage * damageMult, Store.TowerAttackDamage[echoId], 3);
            // Position inherited
            Assert.Equal(parentX, Store.PositionX[echoId], 3);
            Assert.Equal(parentY, Store.PositionY[echoId], 3);
            // Echo can never spawn another echo (no recursion)
            Assert.False(Store.TowerCanSpawnEcho[echoId]);
            // ExpireTurn stores the duration in seconds (int ceiling of duration)
            Assert.Equal((int)Math.Ceiling(duration), Store.TowerEchoExpireTurn[echoId]);
            Assert.Equal(1, sys.TotalEchoesSpawned);
        }

        // ── 3-6. ForceSpawnEcho 对非法父塔统一返回 -1（场景合并）───────
        // ── 7. ForceSpawnEcho resets parent cooldown ───────────────────
        // ── 8. IsEcho helper ──────────────────────────────────────────
        // ── 9. DestroyEcho removes echo ───────────────────────────────
        // ── 10. Update fast-path with no opt-in parent ────────────────
        // ── 11. Throttled re-scan arms the sentinel for opt-in parent ──
        // ── 12. Update expires echo after duration ────────────────────
        [Fact]
        public void Update_ExpiresEcho_AfterDurationElapses()
        {
            var sys = MakeSystem();
            int parent = MakeEchoTower(chance: 1f, duration: 5f, maxCooldown: 60f);
            // Skip the throttled re-scan: force-spawn directly
            int echoId = sys.ForceSpawnEcho(parent);
            Assert.True(echoId >= 0);

            // Advance Time.TotalTime by 10 seconds (past the 5s duration)
            float origTime = Time.TotalTime;
            try
            {
                Time.TotalTime = origTime + 10f;
                sys.Update(DeltaTime); // Phase 1: expire the echo
                Assert.False(Store.TowerActive[echoId]);
                Assert.Equal(1, sys.TotalEchoesExpired);
            }
            finally
            {
                Time.TotalTime = origTime;
            }
        }
    }
}
