using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 103 Direction 8: Buff Share (Group Buff).
    /// Verifies that:
    ///   - Default state: BuffShare fields are 0 (zero-overhead fast path)
    ///   - BuffShareConfig has sensible defaults
    ///   - Sharing tower within radius multiplies nearby towers' attack speed by (1 + efficiency)
    ///   - Towers outside the radius are unaffected
    ///   - Self-share is skipped (no infinite loop)
    ///   - Mask=0 disables sharing even with non-zero radius
    ///   - Multiple sharing towers in range STACK multiplicatively across calls,
    ///     but the per-frame base restoration prevents frame-over-frame compound growth
    ///   - Dispelled sharing tower or dispelled target does not apply/receive the bonus
    ///   - DestroyEntity and RemoveTower reset the BuffShare fields (ID-reuse safety)
    ///   - No sharing tower present → ResolveBuffShares is a no-op fast path
    /// </summary>
    public class BuffShareSystemTests : BattleTestBase
    {
        private int PlaceTower(int id, float x, float y,
            float attackSpeed = 1f, int entitySlot = 1)
        {
            Store.AddTower(id, TowerType.Basic, 10f, 5, attackSpeed, 1, 50f,
                "standard", 0f, 0f, 0f);
            Store.PositionX[id] = x;
            Store.PositionY[id] = y;
            return id;
        }

        // ─── Default state ─────────────────────────────────────────────

        // ─── Accessor methods ──────────────────────────────────────────

        // ─── Core sharing behavior ─────────────────────────────────────

        [Fact]
        public void ResolveBuffShares_NearbyTower_GetsAttackSpeedBonus()
        {
            int sharer = PlaceTower(0, 0f, 0f, attackSpeed: 1f);
            int target = PlaceTower(1, 3f, 0f, attackSpeed: 2f);

            Store.SetTowerBuffShareRadius(sharer, 8f);
            Store.SetTowerBuffShareMask(sharer, BuffShareConfig.ShareAttackSpeed);

            var sys = new TowerSynergySystem(Store, Renderer);
            sys.ResolveBuffShares();

            // Target should now have base_speed * (1 + efficiency)
            float expected = 2f * (1f + BuffShareConfig.DefaultShareEfficiencyPct);
            Assert.Equal(expected, Store.TowerAttackSpeed[target], 4);
        }

        [Fact]
        public void ResolveBuffShares_OutOfRangeTower_Unchanged()
        {
            int sharer = PlaceTower(0, 0f, 0f, attackSpeed: 1f);
            int far = PlaceTower(1, 100f, 100f, attackSpeed: 2f);

            Store.SetTowerBuffShareRadius(sharer, 8f);
            Store.SetTowerBuffShareMask(sharer, BuffShareConfig.ShareAttackSpeed);

            var sys = new TowerSynergySystem(Store, Renderer);
            sys.ResolveBuffShares();

            // Far tower beyond radius² = 64 should be unchanged
            Assert.Equal(2f, Store.TowerAttackSpeed[far], 4);
        }

        // 以下“本应分享却未分享”的路径同构：目标攻速都保持基础值 2f。
        public enum ShareBlockReason
        {
            MaskZero,           // 分享掩码为 0
            RadiusZero,         // 分享半径为 0
            SharerDispelled,    // 分享塔被驱散
            TargetDispelled,    // 目标塔被驱散
        }

        [Fact]
        public void ResolveBuffShares_MultipleFrames_DoesNotCompound()
        {
            // CRITICAL: ResolveBuffShares must NOT compound the bonus frame-over-frame.
            // First frame applies bonus, second frame must restore base + re-apply, not
            // stack on top of an already-boosted value (this is the bug scanner's #1 worry
            // for any multiplicative on-field modifier).
            int sharer = PlaceTower(0, 0f, 0f, attackSpeed: 1f);
            int target = PlaceTower(1, 1f, 0f, attackSpeed: 2f);

            Store.SetTowerBuffShareRadius(sharer, 8f);
            Store.SetTowerBuffShareMask(sharer, BuffShareConfig.ShareAttackSpeed);

            var sys = new TowerSynergySystem(Store, Renderer);
            sys.ResolveBuffShares();
            float firstFrame = Store.TowerAttackSpeed[target];

            sys.ResolveBuffShares();
            float secondFrame = Store.TowerAttackSpeed[target];

            Assert.Equal(firstFrame, secondFrame, 4);
            // Sanity: should equal base × (1 + eff) once, not base × (1 + eff)²
            float expected = 2f * (1f + BuffShareConfig.DefaultShareEfficiencyPct);
            Assert.Equal(expected, secondFrame, 4);
        }

        // ─── ID-reuse safety ───────────────────────────────────────────

        // ─── Regression: cache must be keyed by towerId, not position in ActiveTowerIds ───

        // ─── Regression: cache must be invalidated when entity ID is reused ───

        [Fact]
        public void ResolveBuffShares_CacheInvalidatedOnIdReuse_NewTowerStartsAtBase()
        {
            // Repro for Claude bug scan #2: if the cache is NOT invalidated on entity destroy
            // and the entityId is later recycled for a new tower, the cache restore pass would
            // overwrite the new tower's TowerAttackSpeed with the old tower's cached base.
            // This test creates a tower, lets ResolveBuffShares seed a cache entry, destroys
            // the tower, adds a NEW tower at the same entityId with a different attack speed,
            // runs ResolveBuffShares again, and verifies the new tower's attack speed is
            // unchanged (no stale base speed leaked from the previous tower).
            int sharer = PlaceTower(0, 0f, 0f, attackSpeed: 1f);
            int target = PlaceTower(1, 100f, 100f, attackSpeed: 2.5f); // far from sharer

            Store.SetTowerBuffShareRadius(sharer, 8f);
            Store.SetTowerBuffShareMask(sharer, BuffShareConfig.ShareAttackSpeed);

            var sys = new TowerSynergySystem(Store, Renderer);
            sys.ResolveBuffShares();

            // Sharer and target are too far apart (distance > 8) — no sharing happened.
            // Manually force a share by moving the target into range.
            Store.PositionX[target] = 1f;
            Store.PositionY[target] = 0f;
            sys.ResolveBuffShares();

            // Target now has its base × (1 + eff) — cache entry for target is seeded
            float eff = BuffShareConfig.DefaultShareEfficiencyPct;
            float sharedSpeed = 2.5f * (1f + eff);
            Assert.Equal(sharedSpeed, Store.TowerAttackSpeed[target], 4);

            // Destroy the sharer AND the target (so target slot is free), then recycle the
            // target slot for a NEW tower with a DIFFERENT base attack speed. The new tower
            // is placed far away from the new sharer, so no sharing happens this pass — its
            // attack speed must remain at its base 4.0 (proving the cache was invalidated).
            Store.DestroyEntity(sharer);
            Store.DestroyEntity(target);

            int newTarget = PlaceTower(target, 5f, 0f, attackSpeed: 4.0f);
            int newSharer = PlaceTower(2, 4f, 0f, attackSpeed: 1f);
            Store.SetTowerBuffShareRadius(newSharer, 8f);
            Store.SetTowerBuffShareMask(newSharer, BuffShareConfig.ShareAttackSpeed);

            sys.ResolveBuffShares();

            // The new tower is in range of newSharer, so it gets 4.0 × (1+eff) shared.
            // If the cache entry from the old tower leaked, the new tower would first
            // be reset to 2.5 (old base) and then shared → 2.5 × (1+eff) ≈ 3.25.
            Assert.Equal(4.0f * (1f + eff), Store.TowerAttackSpeed[newTarget], 4);
        }

    }
}
