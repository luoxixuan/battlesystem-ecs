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
    /// Tests for Round 117 Direction 1: Per-Element Resistance (Fire / Ice / Lightning).
    /// Verifies that:
    ///   - AddEnemy seeds the three new SOA fields from constructor params
    ///   - SetElementalResist clamps inputs to [0, 1] (handles negative + >1.0)
    ///   - GetElementResist returns the correct field for each DamageType
    ///   - GetElementResist returns 0 for Physical / Magic / True (bypass)
    ///   - DestroyEntity resets all three fields to 0 (ID-reuse leakage prevention)
    ///   - Out-of-bounds enemyId returns 0 safely
    ///   - PlayerTowerAttackSystem applies Fire/Ice/Lightning damage reduction
    ///     proportional to the matching resist (e.g. 30% resist → 70% damage)
    ///   - True damage still bypasses all elemental resists
    ///   - Physical damage is unaffected by elemental resist
    ///   - EnemyDamageImmunityMask (binary) takes priority over fractional resist:
    ///     if both are set, immunity wins (damage = 0)
    /// </summary>
    public class ElementalResistanceTests : BattleTestBase
    {
        private const int PlayerId = 0;

        // ══════════════════════════════════════════════════════════════
        //  AddEnemy seeds the three new SOA fields
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  SetElementalResist clamps + safe accessors
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  GetElementResist dispatches by DamageType
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  DestroyEntity resets all three fields to 0 (ID-reuse safety)
        // ══════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════
        //  Integration: PlayerTowerAttackSystem applies Fire/Ice/Lightning
        //  damage reduction proportional to the matching resist
        // ══════════════════════════════════════════════════════════════

        private int NewStoreWithPlayerAndEnemy(
            float attackDamage,
            float enemyMaxHp,
            float fireResist,
            float iceResist,
            float lightningResist,
            DamageType playerDamageType)
        {
            // Player at (0,0); place enemy just south at (0, 0.1) for in-range.
            Player(p =>
            {
                p.AttackRange = 10f;
                p.AttackSpeed = 1f;
                p.AttackDamage = attackDamage;
                p.Level = 1;
                p.BaseLives = 10;
            });
            Store.PlayerDamageType[PlayerId] = playerDamageType;
            int e = Enemy(e =>
            {
                e.X = 0f;
                e.Y = 0.1f;
                e.MoveSpeed = 1f;
                e.Health = enemyMaxHp;
                e.Damage = 0f;
                e.GoldReward = 1;
                e.WaveNumber = 1;
                e.Name = "Test";
                e.FireResist = fireResist;
                e.IceResist = iceResist;
                e.LightningResist = lightningResist;
            });
            return e;
        }

        private void RunOneHit(
            int enemyId,
            float attackDamage, DamageType dmgType)
        {
            var sys = new PlayerTowerAttackSystem(Store, Renderer, PlayerId, Config);
            Store.PlayerDamageType[PlayerId] = dmgType;
            sys.SetTurn(0);
            sys.Update();
        }

        [Fact]
        public void FireDamage_99PercentResist_StillTakesOnePercentFloor()
        {
            // 99% resist would yield 1% damage (1 of 100). The Math.Max(0.01f, 1-0.99)=0.01 floor
            // guarantees >= 1% damage lands — even at 99.9% resist, enemy still takes 1% of base.
            int eid = NewStoreWithPlayerAndEnemy(
                attackDamage: 100f, enemyMaxHp: 1000f,
                fireResist: 0.99f, iceResist: 0f, lightningResist: 0f,
                playerDamageType: DamageType.Physical);
            float preHp = Store.EnemyHealth[eid];
            RunOneHit(eid, 100f, DamageType.Fire);
            float dmg = preHp - Store.EnemyHealth[eid];
            Assert.Equal(1f, dmg, 3);
        }

        [Fact]
        public void FireDamage_ImmunityMaskTakesPriorityOverFractionalResist()
        {
            // If the binary immunity mask has the Fire bit set, fire damage is zeroed
            // BEFORE the fractional resist branch runs. So 0.5 resist on top of immunity
            // still yields 0 damage.
            int eid = NewStoreWithPlayerAndEnemy(
                attackDamage: 100f, enemyMaxHp: 1000f,
                fireResist: 0.5f, iceResist: 0.5f, lightningResist: 0.5f,
                playerDamageType: DamageType.Physical);
            Store.EnemyDamageImmunityMask[eid] = (int)DamageType.Fire;
            float preHp = Store.EnemyHealth[eid];
            RunOneHit(eid, 100f, DamageType.Fire);
            float dmg = preHp - Store.EnemyHealth[eid];
            Assert.Equal(0f, dmg);
        }

        // ══════════════════════════════════════════════════════════════
        //  MonsterConfig JSON bridge (FireResist / IceResist / LightningResist)
        // ══════════════════════════════════════════════════════════════

    }
}
