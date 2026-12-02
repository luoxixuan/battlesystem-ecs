using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Components;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Core damage formula tests — armor, magic resist, true damage, shield absorption.
    /// 公式在 TowerAttackSystem / PlayerTowerAttackSystem 的真实攻击路径中生效；
    /// 本文件不再在测试内复刻公式，只通过 DamageEnemy（存储层真实路径）
    /// 与 PlayerTowerAttackSystem（真实攻击链路）断言可观测结果。
    /// </summary>
    public class DamageFormulaTests : BattleTestBase
    {
        // ══════════════════════════════════════════════════════════════
        //  DamageEnemy：护盾吸收与直接伤害（存储层真实路径）
        // ══════════════════════════════════════════════════════════════

        [Fact]
        public void DamageEnemy_ShieldAbsorbsFirst()
        {
            Player(); // 伤害来源（DamageResolver 需要玩家实体）
            int eid = Enemy();
            Store.EnemyShield[eid] = 25f;

            DamageEnemy(eid, 20f);
            Assert.Equal(100f, Store.EnemyHealth[eid]);
            Assert.Equal(5f, Store.EnemyShield[eid]);
        }

        // ══════════════════════════════════════════════════════════════
        //  真实攻击路径：PlayerTowerAttackSystem 应用护甲/魔抗/真伤
        // ══════════════════════════════════════════════════════════════

        /// <summary>驱动一次真实玩家攻击，返回敌人实际承受的伤害。</summary>
        private float DrivePlayerAttackAndGetDamage(float attackDamage, DamageType playerDamageType, float armor, float magicResist)
        {
            int pid = Player(p =>
            {
                p.AttackDamage = attackDamage;
                p.AttackRange = 10f;
            });
            Store.PlayerDamageType[pid] = playerDamageType;

            // 敌人放在玩家正下方 0.1 格，满足 PlayerTowerAttackSystem 的 enemyY > playerY 射界。
            int eid = Enemy(e =>
            {
                e.X = 0f;
                e.Y = 0.1f;
                e.Health = 1000f;
            });
            Store.EnemyArmor[eid] = armor;
            Store.EnemyMagicResist[eid] = magicResist;

            var attack = new BattleSystemECS.Systems.PlayerTowerAttackSystem(Store, Renderer, pid, Config);
            attack.SetTurn(0);
            float preHp = Store.EnemyHealth[eid];
            attack.Update();
            return preHp - Store.EnemyHealth[eid];
        }

        [Fact]
        public void RealAttack_FullArmor_ClampsAt95PercentBeforeMitigation()
        {
            // 生产路径先把护甲钳到 0.95：100 × max(0.01, 1 - 0.95) = 5。
            float damage = DrivePlayerAttackAndGetDamage(100f, DamageType.Physical, armor: 1f, magicResist: 0f);
            Assert.Equal(5f, damage, 3);
        }

        [Fact]
        public void RealAttack_TrueDamage_BypassesArmorAndResist()
        {
            // 真伤不读护甲/魔抗数组，全额穿透。
            float damage = DrivePlayerAttackAndGetDamage(100f, DamageType.True, armor: 1f, magicResist: 1f);
            Assert.Equal(100f, damage, 3);
        }

        // ══════════════════════════════════════════════════════════════
        //  Weather / Day-Night 默认状态（只读默认值，不做纯回读往返）
        // ══════════════════════════════════════════════════════════════

    }
}
