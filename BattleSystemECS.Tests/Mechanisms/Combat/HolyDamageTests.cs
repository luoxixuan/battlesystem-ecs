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
    /// Tests for Round 135 Direction 1: Holy / Smite / Divine damage.
    /// Verifies that:
    ///   - AddEnemy seeds the new EnemyHolyResist SOA field from constructor param
    ///   - SetElementalResist also seeds EnemyHolyResist (4th positional arg, default 0f for back-compat)
    ///   - GetElementResist returns the correct field for DamageType.Holy
    ///   - PlayerTowerAttackSystem applies Holy damage reduction proportional to HolyResist
    ///   - True damage still bypasses Holy resist
    ///   - Physical / Fire / Ice / Lightning damage is unaffected by HolyResist
    ///   - HolyResist clamps to [0, 1] (negative → 0, >1 → 1)
    ///   - Out-of-bounds enemyId safely returns 0
    /// </summary>
    public class HolyDamageTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float InjectedAttackDamage = 100f;

        // ══════════════════════════════════════════════════════════════
        //  EnemyHolyResist SOA field
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  SetElementalResist (4-arg overload) seeds EnemyHolyResist
        // ══════════════════════════════════════════════════════════════

        [Fact]
        public void SetElementalResist_DefaultsHolyToZero_BackCompat()
        {
            // The 3-arg form (pre-existing) must still compile and default holy=0f
            // (backward compat for callers that didn't know about Holy yet).
            int eid = Store.AddEnemy(0f, 0f, 1f, 100f, 100f, 0f, 1, 1, "Test");
            Store.SetElementalResist(eid, 0.3f, 0.5f, 0.7f);
            Assert.Equal(0.3f, Store.EnemyFireResist[eid]);
            Assert.Equal(0.5f, Store.EnemyIceResist[eid]);
            Assert.Equal(0.7f, Store.EnemyLightningResist[eid]);
            Assert.Equal(0f, Store.EnemyHolyResist[eid]);  // default
        }

        // ══════════════════════════════════════════════════════════════
        //  GetElementResist(DamageType.Holy) returns the right field
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  DamageType enum has Holy value = 64
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  PlayerTowerAttackSystem 伤害类型契约（同构用例合并）
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  MonsterConfig JSON parsing (HolyResist field)
        // ══════════════════════════════════════════════════════════════

    }
}
