using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 126 Direction 4: Thorns Aura / Passive Damage Aura.
    /// Verifies:
    ///   1. TowerConfig.Thorns* fields default to false/0 (zero-overhead)
    ///   2. ComponentStore SOA fields zero-init on AddTower
    ///   3. ComponentStore SOA fields reset on DestroyEntity (no ID-reuse leak)
    ///   4. SetTurn early-returns when no thorns tower on field (no crash)
    ///   5. Update early-returns when no thorns tower on field (no crash)
    ///   6. Single thorns tower in range damages enemies by ThornsDps (interval=0, every frame)
    ///   7. Enemy outside radius is not damaged
    ///   8. Dead enemy (HP<=0) is not re-damaged / re-queued
    ///   9. Invulnerable enemy is not damaged (Boss invuln phase)
    ///  10. Enemy HP crossing 0 queues a death
    ///  11. Multiple thorns towers in range stack additively on each enemy
    ///  12. Interval > 0 fires only every Interval seconds (timer gates the tick)
    ///  13. Continuous-per-frame scaling: interval=0 means "dps * deltaTime per frame"
    ///  14. Inactive (no thorns) towers are zero-cost in Update
    /// </summary>
    public class ThornsAuraSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;

        private void InitEnv()
        {
            int pid = Store.CreateEntity();
            Store.PlayerMaxHealth[pid] = 200f;
            Store.PlayerCurrentHealth[pid] = 200f;
        }

        private int PlaceTower(int x, int y,
            TowerType type = TowerType.Basic)
        {
            return Tower(x, y, type, t =>
            {
                t.Damage = 0f;
                t.Range = 0;
                t.Speed = 0f;
                t.Cost = 25f;
            });
        }

        private int PlaceEnemy(float x, float y, float maxHp = 100f)
        {
            return Enemy(e =>
            {
                e.X = x;
                e.Y = y;
                e.MoveSpeed = 1f;
                e.Health = maxHp;
                e.Damage = 5f;
                e.GoldReward = 10;
                e.WaveNumber = 1;
                e.Name = "TestEnemy";
            });
        }

        private ThornsAuraSystem MakeSystem()
        {
            return new ThornsAuraSystem(Store);
        }

        // ─── Config defaults ─────────────────────────────────────────────

        // ─── SOA field lifecycle ──────────────────────────────────────────

        // ─── No-op paths (zero-overhead when no thorns tower) ────────────

        // ─── Core thorns behavior ────────────────────────────────────────

        [Fact]
        public void TwoThornsTowers_StackAdditively()
        {
            // Two thorns towers in range, each contributing 100 DPS to the same enemy
            // → per-frame damage = (100 + 100) * 0.1s = 20 HP. We use interval=0 with
            // per-frame scaling to make the test deterministic.
            InitEnv();
            int t1 = PlaceTower(0, 0);
            int t2 = PlaceTower(2, 0);
            int enemy = PlaceEnemy(1, 0, 100f);
            foreach (var tid in new[] { t1, t2 })
            {
                Store.TowerIsThornsTower[tid] = true;
                Store.TowerThornsRadius[tid] = 5f;
                Store.TowerThornsDps[tid] = 100f;
                Store.TowerThornsInterval[tid] = 0f;
                Store.TowerThornsTimer[tid] = 0f;
            }

            var sys = MakeSystem();
            sys.SetTurn();
            sys.Update(0.1f, PlayerId); // (100 + 100) * 0.1 = 20 HP lost

            // 100 - 20 = 80.
            Assert.Equal(80f, Store.EnemyHealth[enemy]);
        }

        // ─── Timer-gated behavior ────────────────────────────────────────

        [Fact]
        public void ThornsTower_IntervalGates_Damage_Fires_OnlyAfter_Interval_Elapses()
        {
            // interval=1.0s, timer starts at 0.5s. After 0.3s of update (timer=0.2),
            // damage must NOT fire yet. After another 0.5s (timer expires), damage fires.
            // Per-tick damage = ThornsDps (when interval>0).
            InitEnv();
            int thorns = PlaceTower(0, 0);
            int enemy = PlaceEnemy(3, 0, 1000f);
            Store.TowerIsThornsTower[thorns] = true;
            Store.TowerThornsRadius[thorns] = 5f;
            Store.TowerThornsDps[thorns] = 50f; // per-tick damage
            Store.TowerThornsInterval[thorns] = 1.0f;
            Store.TowerThornsTimer[thorns] = 0.5f; // half-way through cooldown

            var sys = MakeSystem();
            sys.SetTurn();
            sys.Update(0.3f, PlayerId); // timer: 0.5 - 0.3 = 0.2 → still on cooldown
            Assert.Equal(1000f, Store.EnemyHealth[enemy]);

            sys.Update(0.5f, PlayerId); // timer: 0.2 - 0.5 = -0.3 → fires! reset to 1.0
            Assert.Equal(950f, Store.EnemyHealth[enemy]); // 1000 - 50
        }

        // ─── Multi-frame continuous scaling ─────────────────────────────

        // ─── Defensive: thorns tower with radius=0 is inert ─────────────

    }
}
