using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for the Frostbite system (Round 170 Direction 6) — non-stacking
    /// percentage-of-maxHP DoT. Frostbite ticks every ~1 second and deals
    /// (maxHpPct * EnemyMaxHealth) damage per tick. Distinct from Bleed
    /// (stacking, fixed-per-stack) — Frostbite's %-based damage makes it
    /// scale naturally with Boss HP pools.
    /// </summary>
    public class FrostbiteSystemTests : BattleTestBase
    {
        private (FrostbiteSystem sys, int playerId) CreateEnv()
        {
            int playerId = Store.CreateEntity();
            Store.AddPlayer(playerId, 3f, 1f, 1f, 1);
            var sys = new FrostbiteSystem(Store, playerId);
            return (sys, playerId);
        }

        [Fact]
        public void Update_FrostbiteTick_DealsPercentOfMaxHealth()
        {
            var (sys, _) = CreateEnv();
            int eid = Enemy(e => { e.Health = 1000f; });
            // 5% max HP per tick, 5 sec duration
            sys.ApplyFrostbite(eid, 0.05f, 5f);
            // 1.5s update → 1 tick fires (5% × 1000 = 50 dmg)
            sys.Update(1.5f);
            sys.ResolveFrostbiteDamage();
            Assert.Equal(950f, Store.EnemyHealth[eid]);
        }

        [Fact]
        public void Update_Resistance_ReducesEffectivePct()
        {
            var (sys, _) = CreateEnv();
            int eid = Enemy(e => { e.Health = 1000f; });
            // 50% frostbite resistance
            Store.EnemyFrostbiteResistance[eid] = 0.5f;
            sys.ApplyFrostbite(eid, 0.04f, 5f);
            // Effective pct = 0.04 * (1 - 0.5) = 0.02 → 20 dmg per tick
            sys.Update(1.5f);
            sys.ResolveFrostbiteDamage();
            Assert.Equal(980f, Store.EnemyHealth[eid]);
        }

    }
}
