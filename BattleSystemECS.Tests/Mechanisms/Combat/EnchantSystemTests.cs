using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for the Tower Enchantment system (Round 116 Direction 3) — the "imbue" mechanic
    /// that lets a spell or upgrade change which element a tower applies on hit.
    /// 状态读写测试直接测 ComponentStore 的真实 set/get/过期路径；
    /// 伤害倍率 / 元素状态 / 计时器刷新则通过真实 TowerAttackSystem 攻击链路验证，
    /// 不再在测试内复刻 `finalDmg *= 1f + bonus` 等生产公式。
    /// </summary>
    public class EnchantSystemTests : BattleTestBase
    {
        private void CreateEnv()
        {
            Store.CreateEntity();
        }

        // ── Defaults / guards ──

        // ── Set / Get / Clear ──

        // ── Defensive clamping ──

        // ── Auto-expiry ──

        [Fact]
        public void GetTowerEnchantedElement_AfterExpiry_ReturnsZero()
        {
            CreateEnv();
            int tid = Store.CreateEntity();
            Store.AddTower(tid, TowerType.Basic, 1f, 1, 1f, 1, 1f);
            // Expire at turn 5
            Store.SetTowerEnchantment(tid, 1, 0.5f, 2.0f, 5);
            // Before expiry (CurrentFrame is 0 initially)
            Assert.Equal(1, Store.GetTowerEnchantedElement(tid));
            Assert.Equal(0.5f, Store.GetTowerEnchantBonus(tid));
            Assert.Equal(2.0f, Store.GetTowerEnchantDuration(tid));
            // Advance past expiry (BeginFrame() bumps CurrentFrame)
            for (int i = 0; i < 10; i++) Store.BeginFrame();
            // Now expired
            Assert.Equal(0, Store.GetTowerEnchantedElement(tid));
            Assert.Equal(0f, Store.GetTowerEnchantBonus(tid));
            Assert.Equal(0f, Store.GetTowerEnchantDuration(tid));
        }

        // ── Recycle path resets ──

        // ── 真实攻击路径：附魔伤害倍率 / 元素状态 / 计时器 ──────────────

        /// <summary>
        /// 搭一座附魔塔 + 一个正下方敌人，走真实 TowerAttackSystem 攻击链路。
        /// AddTower 已自动注册 ActiveTowerIds；再 AddActiveTowerId 会造成重复开火。
        /// </summary>
        private (int towerId, int enemyId) MakeEnchantedAttackEnv(
            int element, float bonus, float duration, int expiresAtTurn, float towerDamage = 50f)
        {
            int towerId = RawTower(0, 0, TowerType.Basic, towerDamage, range: 10, speed: 10f, level: 1, cost: 50f);
            Store.SetTowerEnchantment(towerId, element, bonus, duration, expiresAtTurn);

            int enemyId = Enemy(e =>
            {
                e.X = 0f;
                e.Y = 1f;
                e.MoveSpeed = 1f;
                e.Health = 1000f;
                e.Damage = 0f;
                e.GoldReward = 1;
                e.WaveNumber = 1;
                e.Name = "EnchantTarget";
            });
            RebuildGrid();

            var attack = new TowerAttackSystem(Store, Renderer);
            attack.SetTurn(0);
            attack.Update(1f);
            return (towerId, enemyId);
        }

        [Fact]
        public void EnchantedAttack_AppliesBonusDamageAndElementStatus()
        {
            // Fire 附魔 +25%：50 × 1.25 = 62.5，同时 OR 上 Fire 状态并把计时器刷新为 3s。
            var (_, eid) = MakeEnchantedAttackEnv(
                element: 1 /*Fire*/, bonus: 0.25f, duration: 3f, expiresAtTurn: -1);

            Assert.Equal(1000f - 62.5f, Store.EnemyHealth[eid], 3);
            Assert.Equal(ElementType.Fire, Store.EnemyElementStatus[eid] & ElementType.Fire);
            Assert.Equal(3f, Store.EnemyElementTimer[eid * 4 + 0], 3);
        }

    }
}
