using System;
using Xunit;
using BattleSystemECS.Tests.Infrastructure;
using BattleSystemECS.Core;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>
    /// Tests for Round 127 Direction 1: Curve-based scaling.
    /// Verifies:
    ///   1. Identity curve returns 1.0f regardless of x
    ///   2. Linear curve matches legacy formula 1 + (x-1) * coefficient
    ///   3. Exponential curve: coef^(x-1), returns 1.0 at x=1
    ///   4. Logarithmic curve: 1 + ln(x+1) * coef
    ///   5. Sigmoid curve: smooth ramp from 1.0 to (1 + coef)
    ///   6. Piecewise curve: linear interp between control points, clamps at ends
    ///   7. CurveTable.Get returns null for unknown id; Evaluate returns 1.0f
    ///   8. Empty/null curve id always evaluates to 1.0f (zero-overhead default)
    ///   9. Register/Get round-trip; duplicate register overwrites
    ///  10. ResetForTests clears the registry (no leakage between tests)
    /// </summary>
    public class CurveTableTests : BattleTestBase
    {
        public CurveTableTests()
        {
            // Each test starts with a clean registry so test ordering can't
            // leak curve definitions between cases. CurveTable.Load is a
            // one-shot in production, but tests need to bypass that.
            CurveTable.ResetForTests();
        }

        private static CurveDef Make(CurveType type, string id,
            float coef = 0f, float mid = 10f, float steep = 0.5f,
            float[][]? controlPoints = null)
        {
            var def = new CurveDef { Id = id, ResolvedType = type, Coefficient = coef, Midpoint = mid, Steepness = steep };
            if (controlPoints != null)
                foreach (var xy in controlPoints) def.ControlPoints.Add(new[] { xy[0], xy[1] });
            return def;
        }

        // ─── Identity ──────────────────────────────────────────────────────
        // ─── Linear (legacy-compat) ────────────────────────────────────────
        // ── 零系数退化：两个几乎相同的 [Fact] 合并为 [Theory]。 ──
        // ─── Exponential ───────────────────────────────────────────────────
        [Fact]
        public void Exponential_ClampsExponentToPreventOverflow()
        {
            // Coefficient = 1.5, x = 1000 → 1.5^999 would overflow float.
            // The clamp at exponent=60 keeps the result in a sane range (< 1e18).
            var def = Make(CurveType.Exponential, "exp", coef: 1.5f);
            float v = def.Evaluate(1000f);
            Assert.False(float.IsInfinity(v), "Exponential must clamp to avoid infinity");
            Assert.True(v > 0f);
        }

        // ─── Logarithmic ───────────────────────────────────────────────────
        // ─── Sigmoid ───────────────────────────────────────────────────────
        // ─── Piecewise ─────────────────────────────────────────────────────
        [Fact]
        public void Piecewise_InterpolatesBetweenPoints()
        {
            // (0, 1) and (10, 2) → at x=5, y should be 1.5
            var def = Make(CurveType.Piecewise, "pw", controlPoints: new[] { new[] { 0f, 1f }, new[] { 10f, 2f } });
            Assert.Equal(1.5f, def.Evaluate(5f), 4);
        }

        // ─── CurveTable (static registry) ──────────────────────────────────
        // ─── Integration: end-to-end curve-driven multiplier ───────────────
    }
}
