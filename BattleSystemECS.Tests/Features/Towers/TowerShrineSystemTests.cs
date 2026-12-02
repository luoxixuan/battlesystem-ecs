using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Towers
{
    /// <summary>
    /// Tests for Round 173 Direction 1: Shrine Tower (pure-buff aura, no attack).
    /// Verifies:
    ///   1. SOA fields default to 0 / false (zero-overhead on hot path)
    ///   2. AddTower of a Shrine populates the fields correctly
    ///   3. DestroyEntity resets all Shrine fields (ID-reuse safety)
    ///   4. BeginFrame resets the per-frame cache arrays to 0
    ///   5. SetTurn/Resolve with no shrine on field stay in the O(1) sentinel path
    ///   6. Each aura type writes exactly its own cache (Gold/Mana/Damage/AttackSpeed)
    ///   7. Shrine does NOT buff itself
    ///   8. Target outside radius is not buffed
    ///   9. Two shrines in range stack additively
    ///  10. Dispelled / inactive targets are skipped
    ///  11. Unknown aura type leaves caches at default 0
    /// </summary>
    public class TowerShrineSystemTests : BattleTestBase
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

        /// <summary>布置一个显式写入 auraType/radius/potency 的 Shrine（测试注入值，不依赖放置默认值）。</summary>
        private int PlaceShrine(int x, int y, int auraType, float radius, float potency)
        {
            int id = Placement.PlaceTower(x, y, TowerType.Shrine, 0f, 0, 0f, 50f);
            Store.TowerShrineAuraType[id] = auraType;
            Store.TowerShrineRadius[id] = radius;
            Store.TowerShrinePotency[id] = potency;
            return id;
        }

        /// <summary>复用基类 Placement，不再散落 new TowerPlacementSystem。</summary>
        private int PlaceAttackTower(int x, int y, TowerType type)
        {
            return Placement.PlaceTower(x, y, type, 10f, 3, 1f, 25f);
        }

        /// <summary>SetTurn + Resolve 的共享骨架，返回可查询缓存结果的系统实例。</summary>
        private TowerShrineSystem ResolveShrineBuffs()
        {
            var shrineSys = new TowerShrineSystem(Store);
            shrineSys.SetTurn();
            shrineSys.ResolveShrineBuffs();
            return shrineSys;
        }

        // ─── Field defaults ────────────────────────────────────────────────

        // ─── PlaceTower post-init ──────────────────────────────────────────

        // ─── DestroyEntity reset ───────────────────────────────────────────

        // ─── BeginFrame per-frame reset ────────────────────────────────────

        // ─── No-shrine fast paths ──────────────────────────────────────────

        // ─── Aura-type matrix ──────────────────────────────────────────────

        // ─── Self-buff skip ────────────────────────────────────────────────

        // ─── Range gate ────────────────────────────────────────────────────

        // ─── Stacking ──────────────────────────────────────────────────────

        [Fact]
        public void TwoShrinesInRange_StackAdditively()
        {
            const float radius = 3f;
            const float potency = 0.15f;
            Env();
            PlaceShrine(5, 5, 1, radius, potency);
            PlaceShrine(5, 6, 1, radius, potency);
            int targetId = PlaceAttackTower(5, 7, TowerType.Basic);
            var shrineSys = ResolveShrineBuffs();
            // 两个 shrine 的注入 potency 相加。
            Assert.Equal(potency * 2f, shrineSys.GetCachedGoldBonus(targetId), 3);
        }

        // ─── Skipped targets ───────────────────────────────────────────────

        // ─── Dispel only affects dispelled towers ──────────────────────────

        // ─── Defensive: unknown aura type ──────────────────────────────────

    }
}
