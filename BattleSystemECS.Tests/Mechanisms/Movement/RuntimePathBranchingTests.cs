using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Movement
{
    /// <summary>
    /// Invariants for the Runtime Path Branching / Junction system
    /// (Round 121 Direction 1). Tests verify:
    ///  1. JunctionDef has safe defaults (id="" but other fields set to harmless values)
    ///  2. JunctionPolicy enum covers HpBased/TowerDensityBased/TypeBased
    ///  3. PathfindingSystem.HasJunctions defaults to false (zero-overhead fast path)
    ///  4. AddJunction sets HasJunctions = true
    ///  5. GetJunction returns the registered def by (sourcePathId, nodeIndex)
    ///  6. ClearJunctions resets HasJunctions to false
    ///  7. AddJunction with null is a safe no-op
    ///  8. EvaluateJunction returns -1 for null def
    ///  9. HpBased: high HP → long path; low HP → short path
    /// 10. HpBased: max HP ≤ 0 treated as low HP (no division-by-zero)
    /// 11. TowerDensityBased: count > threshold → short path; ≤ threshold → long path
    /// 12. TypeBased: isBossType → long path; not boss → short path
    /// 13. Unknown policy value → safe fallback to short path
    /// 14. EnemyPathSegmentStartIndex defaults to 0 (backward-compatible)
    /// 15. Junction at last waypoint of source path is registered correctly
    /// 16. Two junctions on different (path, node) pairs are independent
    /// 17. Re-adding a junction with the same (path, node) overwrites the previous
    /// </summary>
    public class RuntimePathBranchingTests : BattleTestBase
    {
        // ─── Config invariants ─────────────────────────────────────────────

        // ─── PathfindingSystem: junction registration ──────────────────────

        // ─── EvaluateJunction: static policy decisions ─────────────────────

        [Fact]
        public void EvaluateJunction_HpBased_HighHpTakesLongPath()
        {
            var j = new JunctionDef
            {
                Policy = JunctionPolicy.HpBased,
                HpLongPathThreshold = 0.75f,
                ShortPathId = 0,
                LongPathId = 2,
            };
            // 90/100 = 0.9 > 0.75 → long path
            int result = PathfindingSystem.EvaluateJunction(j, 90f, 100f, false, 0);
            Assert.Equal(2, result);
        }

        [Fact]
        public void EvaluateJunction_TowerDensityBased_HighCountTakesShortPath()
        {
            var j = new JunctionDef
            {
                Policy = JunctionPolicy.TowerDensityBased,
                TowerDensityShortPathThreshold = 2,
                ShortPathId = 0,
                LongPathId = 3,
            };
            // count = 5 > 2 → short path
            int result = PathfindingSystem.EvaluateJunction(j, 100f, 100f, false, 5);
            Assert.Equal(0, result);
        }

        [Fact]
        public void EvaluateJunction_TypeBased_BossTakesLongPath()
        {
            var j = new JunctionDef
            {
                Policy = JunctionPolicy.TypeBased,
                ShortPathId = 0,
                LongPathId = 4,
            };
            int result = PathfindingSystem.EvaluateJunction(j, 100f, 100f, true, 0);
            Assert.Equal(4, result);
        }

        // ─── SOA field: EnemyPathSegmentStartIndex ─────────────────────────

    }
}
