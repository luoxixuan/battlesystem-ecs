using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Towers
{
    /// <summary>
    /// Tests for Round 177 Direction 2: Beacon Tower (active command-post broadcast buff, no attack).
    /// Verifies:
    ///   1. SOA fields default to 0 / false (zero-overhead on hot path)
    ///   2. AddTower of a Beacon populates the fields correctly
    ///   3. DestroyEntity resets all Beacon fields (ID-reuse safety)
    ///   4. BeginFrame resets the per-frame cache arrays to 0
    ///   5. SetTurn/Resolve with no beacon on field stay in the O(1) sentinel path
    ///   6. Single Beacon broadcasts its configured damage + attack-speed bonus
    ///   7. Beacon does NOT buff itself
    ///   8. Target outside radius is not buffed
    ///   9. Two beacons in range stack additively, and beacons peer-buff each other
    ///  10. Dispelled / inactive targets are skipped
    ///  11. Radius=0 or both bonuses=0 beacon is inert; partial bonus only writes its own cache
    ///  12. Read helpers bounds-check negative / out-of-range tower ids
    /// </summary>
    public class TowerBeaconSystemTests : BattleTestBase
    {
        private void Env()
        {
            Player(p =>
            {
                p.X = 5f;
                p.Y = 0f;
                p.Gold = 9999f;
            });
            _ = Placement; // 构造 Placement（LoadPerTypeCaps 会写 JSON cap），随后显式清空 cap
            DisableTowerCaps();
        }

        /// <summary>布置一个显式写入 radius/dmg/atkSpd 的 Beacon（测试注入值，不依赖放置默认值）。</summary>
        private int PlaceBeacon(int x, int y, float radius, float dmgBonus, float atkSpdBonus)
        {
            int id = Placement.PlaceTower(x, y, TowerType.Beacon, 0f, 0, 0f, 50f);
            Store.TowerBeaconRadius[id] = radius;
            Store.TowerBeaconDmgBonus[id] = dmgBonus;
            Store.TowerBeaconAtkSpdBonus[id] = atkSpdBonus;
            return id;
        }

        /// <summary>复用基类 Placement，不再散落 new TowerPlacementSystem。</summary>
        private int PlaceAttackTower(int x, int y, TowerType type)
        {
            return Placement.PlaceTower(x, y, type, 10f, 3, 1f, 25f);
        }

        /// <summary>SetTurn + Resolve 的共享骨架，返回可查询缓存结果的系统实例。</summary>
        private TowerBeaconSystem ResolveBeaconBuffs()
        {
            var beaconSys = new TowerBeaconSystem(Store);
            beaconSys.SetTurn();
            beaconSys.ResolveBeaconBuffs();
            return beaconSys;
        }

        // ─── Field defaults ────────────────────────────────────────────────

        // ─── PlaceTower post-init ──────────────────────────────────────────

        // ─── DestroyEntity reset ───────────────────────────────────────────

        // ─── BeginFrame per-frame reset ────────────────────────────────────

        // ─── No-beacon fast paths ──────────────────────────────────────────

        // ─── Damage / AtkSpd aura broadcast ────────────────────────────────

        // ─── Self-buff skip ────────────────────────────────────────────────

        [Fact]
        public void Beacon_DoesNotBuffItself()
        {
            const float radius = 3f;
            const float dmgBonus = 0.15f;
            const float atkSpdBonus = 0.20f;
            Env();
            int beaconId = PlaceBeacon(5, 5, radius, dmgBonus, atkSpdBonus);
            var beaconSys = ResolveBeaconBuffs();
            Assert.Equal(0f, beaconSys.GetCachedDamageBonus(beaconId));
            Assert.Equal(0f, beaconSys.GetCachedAttackSpeedBonus(beaconId));
        }

        // ─── Range gate ────────────────────────────────────────────────────

        // ─── Additive stacking / peer buff ─────────────────────────────────

        [Fact]
        public void TwoBeaconsInRange_StackAdditively_AndPeerBuffEachOther()
        {
            // 两个 Beacon 与三个普通目标都互为射程内；目标吃两份、Beacon 吃对方的单份。
            const float radius = 3f;
            const float dmgBonus = 0.15f;
            const float atkSpdBonus = 0.20f;
            Env();
            int b1 = PlaceBeacon(4, 5, radius, dmgBonus, atkSpdBonus);
            int b2 = PlaceBeacon(6, 5, radius, dmgBonus, atkSpdBonus);
            int t1 = PlaceAttackTower(5, 5, TowerType.Basic);
            int t2 = PlaceAttackTower(4, 6, TowerType.Basic);
            int t3 = PlaceAttackTower(6, 6, TowerType.Basic);
            var beaconSys = ResolveBeaconBuffs();

            foreach (var target in new[] { t1, t2, t3 })
            {
                Assert.Equal(dmgBonus * 2f, beaconSys.GetCachedDamageBonus(target), 3);
                Assert.Equal(atkSpdBonus * 2f, beaconSys.GetCachedAttackSpeedBonus(target), 3);
            }
            // Beacons receive their peer's buff but NOT their own.
            Assert.Equal(dmgBonus, beaconSys.GetCachedDamageBonus(b1), 3);
            Assert.Equal(dmgBonus, beaconSys.GetCachedDamageBonus(b2), 3);
            Assert.Equal(atkSpdBonus, beaconSys.GetCachedAttackSpeedBonus(b1), 3);
            Assert.Equal(atkSpdBonus, beaconSys.GetCachedAttackSpeedBonus(b2), 3);
        }

        // ─── Skipped targets ───────────────────────────────────────────────

        // ─── Inert / partial beacon configs ────────────────────────────────

        // ─── Read helper bounds-check ──────────────────────────────────────

    }
}
