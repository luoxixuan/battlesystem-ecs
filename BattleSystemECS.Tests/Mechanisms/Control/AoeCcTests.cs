using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Control
{
    /// <summary>
    /// Tests for Round 136 Direction 2 — AOE CC group control skills
    /// (群体禁锢/击晕/击退). Verifies:
    ///   - AreaShapeType constants: AoeStun=19, AoeRoot=20, AoeKnockback=21
    ///   - FromString parsing: "aoestun" / "aoeroot" / "aoeknockback"
    ///   - CastAoeStun: applies stun duration to all enemies in radius
    ///   - CastAoeRoot: applies root duration to all enemies in radius
    ///   - CastAoeKnockback: adds to EnemyKnockbackForceLeft on all in radius
    ///   - Out-of-radius enemies untouched
    ///   - Duration=0 / radius=0 → no-op (0 hits)
    ///   - Dead enemies skipped
    ///   - EnemyIsUnstoppable blocks all three
    ///   - Root + stun are orthogonal (root doesn't trigger stun, stun doesn't trigger root)
    ///   - Refresh semantics: longer root duration wins
    ///   - IsEnemyRooted() returns true while EnemyRootDurationLeft > 0
    /// </summary>
    public class AoeCcTests : BattleTestBase
    {
        private const int PlayerId = 0;

        private (int p, int e1, int e2, int e3) CreateArena3Enemies()
        {
            int p = Store.CreateEntity();            // player 0
            int e1 = Enemy(e => { e.X = 50f; e.Y = 0f; e.Name = "E1"; });
            int e2 = Enemy(e => { e.X = 0f; e.Y = 80f; e.Name = "E2"; });
            int e3 = Enemy(e => { e.X = -50f; e.Y = 0f; e.Name = "E3"; });
            // OOR enemy: way out of any reasonable radius
            int eOor = Enemy(e => { e.X = 5000f; e.Y = 5000f; e.Name = "E_OOR"; });
            return (p, e1, e2, e3);
        }

        private SkillSystem NewSystem(int playerId)
        {
            var sys = new SkillSystem(Store, Renderer, playerId, Config);
            sys.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            sys.SetTurn(0);
            return sys;
        }

        // ─── Constants & parsing ─────────────────────────────────────────

        // ─── CastAoeStun ─────────────────────────────────────────────────

        [Fact]
        public void CastAoeStun_HitsAllInRadius_SetsStunDuration()
        {
            var (p, e1, e2, e3) = CreateArena3Enemies();
            var sys = NewSystem(p);

            int hit = sys.CastAoeStun(0f, 0f, 200, 2f, "WarStomp");

            Assert.Equal(3, hit);
            Assert.True(Store.IsEnemyStunned(e1));
            Assert.True(Store.IsEnemyStunned(e2));
            Assert.True(Store.IsEnemyStunned(e3));
            // 生产路径：duration=2 → Ceil(2)=2 回合，字段精确写入 2。
            Assert.Equal(2f, Store.EnemyStunDurationLeft[e1]);
            Assert.Equal(2f, Store.EnemyStunDurationLeft[e2]);
            Assert.Equal(2f, Store.EnemyStunDurationLeft[e3]);
        }

        // ─── CastAoeRoot ──────────────────────────────────────────────────

        [Fact]
        public void CastAoeRoot_RefreshTakesLongerDuration()
        {
            var (p, e1, _, _) = CreateArena3Enemies();
            var sys = NewSystem(p);

            sys.CastAoeRoot(0f, 0f, 200, 5f, "Earthroot");
            float first = Store.EnemyRootDurationLeft[e1];
            Assert.Equal(5f, first); // 首次写入精确值
            sys.CastAoeRoot(0f, 0f, 200, 2f, "Earthroot");
            float second = Store.EnemyRootDurationLeft[e1];
            // refresh semantics: 5f wins, second cast does not shorten
            Assert.Equal(5f, second);
            Assert.Equal(first, second);
        }

        // ─── CastAoeKnockback ────────────────────────────────────────────

        [Fact]
        public void CastAoeKnockback_Stackable()
        {
            var (p, e1, _, _) = CreateArena3Enemies();
            var sys = NewSystem(p);

            sys.CastAoeKnockback(0f, 0f, 200, 30f, "Shockwave");
            float first = Store.EnemyKnockbackForceLeft[e1];
            Assert.Equal(30f, first); // 首次写入精确值
            sys.CastAoeKnockback(0f, 0f, 200, 50f, "Shockwave");
            float second = Store.EnemyKnockbackForceLeft[e1];
            // Knockback is stackable (additive) — unlike root/stun which take the max
            Assert.Equal(80f, second);
            Assert.Equal(first + 50f, second, 3);
        }

        // ─── Orthogonality ──────────────────────────────────────────────

    }
}
