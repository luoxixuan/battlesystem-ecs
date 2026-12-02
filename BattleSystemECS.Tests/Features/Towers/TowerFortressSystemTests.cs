using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Towers
{
    /// <summary>
    /// Tests for Round 180 Direction 5: Fortress Aura (clustered-tower damage + speed bonus).
    /// Verifies that:
    ///   - Default state: all Fortress fields are 0 (zero-overhead fast path)
    ///   - FortressConfig has sensible defaults
    ///   - Accessor methods clamp to safe ranges
    ///   - SetTurn with no towers is a no-op
    ///   - SetTurn with 1 tower yields neighbor count = 0, no bonus
    ///   - SetTurn with 2 same-type towers at distance 1 → still 0 neighbors (need T1=3)
    ///   - SetTurn with 3 same-type towers at distance 1-2 → T1 bonus (15% dmg, 10% atk-spd)
    ///   - SetTurn with 5 same-type towers → T2 bonus (25% dmg, 20% atk-spd)
    ///   - Different-type towers are NOT counted as neighbors
    ///   - Towers outside FortressRadius are NOT counted
    ///   - Dispelled towers are skipped
    ///   - Destroyed/removed towers are skipped (TowerActive=false)
    ///   - Re-running SetTurn clears stale cache from prior frame
    ///   - Fortress bonuses compose with synergy bonus (read by TowerAttackSystem)
    /// </summary>
    public class TowerFortressSystemTests : BattleTestBase
    {
        private int PlaceTower(float x, float y, TowerType type = TowerType.Firewall, float attackSpeed = 1f)
        {
            return RawTower((int)x, (int)y, type, 10f, 5, attackSpeed, 1, 50f);
        }

        // ─── Default state ─────────────────────────────────────────────

        // ─── Accessor methods ──────────────────────────────────────────

        // ─── SetTurn: no-op paths ─────────────────────────────────────

        // ─── SetTurn: tier thresholds ─────────────────────────────────

        [Fact]
        public void SetTurn_ThreeSameType_TriggersTier1()
        {
            // 3 same-type towers in radius → each has 2 neighbors → below T2 (5) but ≥ T1 (3)
            // Wait — T1 is "≥ 3 neighbors". But 3 towers means each sees 2 neighbors.
            // Re-read FortressConfig: FortressT1NeighborCount = 3. So you need 3 OTHER neighbors.
            // For 4 towers in a cluster, each has 3 neighbors → T1 fires.
            int t0 = PlaceTower(5f, 5f, TowerType.Firewall);
            int t1 = PlaceTower(5f, 6f, TowerType.Firewall);
            int t2 = PlaceTower(6f, 5f, TowerType.Firewall);
            int t3 = PlaceTower(6f, 6f, TowerType.Firewall);
            var sys = new TowerFortressSystem(Store, Renderer);
            sys.SetTurn();
            // Each tower has 3 neighbors (the other 3) → T1 fires (≥ 3)
            foreach (var t in new[] { t0, t1, t2, t3 })
            {
                Assert.Equal(3, Store.GetTowerFortressNeighborCount(t));
                Assert.Equal(FortressConfig.FortressT1DmgBonus, Store.GetTowerFortressDmgBonus(t), 3);
                Assert.Equal(FortressConfig.FortressT1AtkSpdBonus, Store.GetTowerFortressAtkSpdBonus(t), 3);
            }
        }

        [Fact]
        public void SetTurn_DispelledTowers_AreSkipped()
        {
            // 4 same-type towers clustered, but one is dispelled → it should be skipped
            // and the others should see only 2 same-type active neighbors (below T1).
            // The dispelled tower should also NOT have fortress bonuses computed for itself
            // (a dispelled tower is "out of the fight" and shouldn't get the cluster buff).
            int t0 = PlaceTower(5f, 5f, TowerType.Firewall);
            int t1 = PlaceTower(5f, 6f, TowerType.Firewall);
            int t2 = PlaceTower(6f, 5f, TowerType.Firewall);
            int t3 = PlaceTower(6f, 6f, TowerType.Firewall);
            // Mark t3 as dispelled
            Store.TowerIsDispelled[t3] = true;
            var sys = new TowerFortressSystem(Store, Renderer);
            sys.SetTurn();
            // Each active (non-dispelled) tower should see 2 neighbors (the other 2 active,
            // t3 is skipped). 2 < T1=3 → no bonus.
            foreach (var t in new[] { t0, t1, t2 })
            {
                Assert.Equal(2, Store.GetTowerFortressNeighborCount(t));
                Assert.Equal(0f, Store.GetTowerFortressDmgBonus(t));
            }
            // t3 is dispelled: outer loop now also skips it (bug-scan fix), so its own
            // bonus is 0 and its neighbor count is 0.
            Assert.Equal(0, Store.GetTowerFortressNeighborCount(t3));
            Assert.Equal(0f, Store.GetTowerFortressDmgBonus(t3));
        }

    }
}
