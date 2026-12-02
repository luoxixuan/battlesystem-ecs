using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 101 Direction 10: Mana Drain (tower → enemy).
    /// 吸蓝语义一律走 TowerAttackSystem 真实攻击路径验证：
    /// 放塔 → RebuildSpatialGrid → SetTurn → Update，再断言法力变化。
    /// 测试内不再复刻吸蓝公式、不做字段写读回环。
    /// </summary>
    public class ManaDrainSystemTests : BattleTestBase
    {
        private const float PlayerMaxMana = 500f;

        /// <summary>真实攻击一次，返回 (attack, towerId, enemyId)。</summary>
        private (TowerAttackSystem attack, int towerId, int enemyId) AttackWithDrain(
            float drainPct, float towerCap, float enemyMaxMana, float enemyCurrentMana)
        {
            int playerId = Store.PlayerEntityId;
            if (!Store.GetEntityHandle(playerId).IsValid)
                Store.AddPlayer(playerId, 1f, 1f, 10f, 1);
            Store.PlayerMaxMana[playerId] = PlayerMaxMana;
            Store.PlayerMana[playerId] = 0f;

            int towerId = Tower(0, 0, TowerType.Basic, t =>
            {
                t.Damage = 10f;
                t.Range = 10;
                t.Speed = 10f;
            });
            Store.TowerManaDrainPct[towerId] = drainPct;
            Store.TowerManaDrainCap[towerId] = towerCap; // 0 = 使用全局 cap

            int enemyId = Enemy(e => { e.Name = "ManaWielder"; e.Health = 1000f; });
            Store.PositionX[enemyId] = 0f;
            Store.PositionY[enemyId] = 1f;
            Store.EnemyMaxMana[enemyId] = enemyMaxMana;
            Store.EnemyCurrentMana[enemyId] = enemyCurrentMana;

            Store.RebuildSpatialGrid();
            var attack = new TowerAttackSystem(Store, Renderer);
            attack.SetTurn(0);
            attack.Update(1f);
            return (attack, towerId, enemyId);
        }

        // ─── Default state — backward compat ─────────────────────────────

        // ─── 真实攻击路径：吸蓝与 cap ────────────────────────────────────

        [Fact]
        public void Attack_RespectsGlobalCap()
        {
            // 塔 cap=0 → 使用全局 ManaDrainCap；pct=1 时吸取量恰好等于全局 cap。
            float expectedCap = ManaDrainConfig.ManaDrainCap;
            var (_, _, enemyId) = AttackWithDrain(drainPct: 1f, towerCap: 0f,
                enemyMaxMana: 1000f, enemyCurrentMana: 1000f);
            int playerId = Store.PlayerEntityId;

            Assert.Equal(expectedCap, 1000f - Store.EnemyCurrentMana[enemyId], 3);
            Assert.Equal(expectedCap, Store.PlayerMana[playerId], 3);
        }

        [Fact]
        public void Attack_PerTowerCapOverridesGlobal()
        {
            // 注入 towerCap=25（小于全局 cap），吸取量被每塔 cap 封顶。
            var (_, _, enemyId) = AttackWithDrain(drainPct: 1f, towerCap: 25f,
                enemyMaxMana: 1000f, enemyCurrentMana: 1000f);
            int playerId = Store.PlayerEntityId;

            Assert.Equal(975f, Store.EnemyCurrentMana[enemyId], 3);
            Assert.Equal(25f, Store.PlayerMana[playerId], 3);
        }

        // ─── 零法力边界（真实路径，非纯字段读取） ───────────────────────

        // ─── ID-reuse safety ────────────────────────────────────────────

    }
}
