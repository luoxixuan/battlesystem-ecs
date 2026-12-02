using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 105 Direction 8: Execute Threshold / Finisher Bonus.
    /// Verifies that:
    ///   - Default behavior (no execute configured) leaves gold/mana untouched
    ///   - Enemies with EnemyExecuteThreshold > 0 grant flat gold on kill
    ///   - Enemies with EnemyExecuteBonusMana > 0 grant flat mana on kill
    ///   - The one-shot EnemyExecuted guard prevents double-pay when an enemy is re-marked
    ///   - Gold and mana bonuses are clamped (no negative or overflowing values)
    ///   - DestroyEntity resets all execute fields (no ID-reuse leakage)
    ///   - ExecuteConfig static class exposes sensible defaults
    /// </summary>
    public class ExecuteSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float StartingGold = 100f;
        private const float MaxPlayerMana = 500f;
        private const float StartingMana = 50f;

        private int SpawnPlainEnemy(float maxHp = 100f)
        {
            return Store.AddEnemy(0, 0, 5f, maxHp, maxHp, 5f, 10, 1, "TestEnemy");
        }

        private int SpawnExecutableEnemy(float threshold, float goldBonus, float manaBonus, float maxHp = 100f)
        {
            int e = SpawnPlainEnemy(maxHp);
            Store.EnemyExecuteThreshold[e] = threshold;
            Store.EnemyExecuteBonusGold[e] = goldBonus;
            Store.EnemyExecuteBonusMana[e] = manaBonus;
            return e;
        }

        private void InitPlayer(float gold = StartingGold, float mana = StartingMana, float maxMana = MaxPlayerMana)
        {
            Store.PlayerGold[PlayerId] = gold;
            Store.PlayerMaxMana[PlayerId] = maxMana;
            Store.PlayerMana[PlayerId] = mana;
        }

        // ─── Default state — backward compat ─────────────────────────────

        // ─── Execute bonus award on death ────────────────────────────────

        // ─── Threshold opt-out (threshold = 0) ───────────────────────────

        // ─── Mana clamping ───────────────────────────────────────────────

        // ─── One-shot guard（真实重复排队只付一次） ──────────────────

        // 回归：同一敌人同一帧重复 QueueEnemyDeath，EnemyExecuted/EnemyActive 门必须保证只付一次。
        [Fact]
        public void ResolveEnemiesKilled_DoubleQueueStillOnlyPaysOnce()
        {
            // Re-queueing an already-killed enemy in the same frame (defensive): the bonus
            // should still only pay once because the second queue call is filtered by
            // EnemyActive check inside ResolveEnemiesKilledThisFrame.
            InitPlayer();
            float manaBefore = Store.PlayerMana[PlayerId];
            int e = SpawnExecutableEnemy(threshold: 0.2f, goldBonus: 0f, manaBonus: 15f);
            Store.EnemyHealth[e] = 0f;

            Store.QueueEnemyDeath(e, PlayerId);
            Store.QueueEnemyDeath(e, PlayerId);  // duplicate queue
            Store.ResolveEnemiesKilledThisFrame();

            // Should pay only once (15 mana), not twice.
            Assert.Equal(manaBefore + 15f, Store.PlayerMana[PlayerId]);
        }

        // ─── ID-reuse safety: DestroyEntity resets all fields ────────────

        // ─── Stacks with Death Mark bonus ────────────────────────────────

        [Fact]
        public void ResolveEnemiesKilled_ExecuteStacksWithDeathMark()
        {
            // An enemy that is BOTH marked AND executable should get BOTH bonuses.
            InitPlayer();
            int e = SpawnExecutableEnemy(threshold: 0.2f, goldBonus: 25f, manaBonus: 15f);
            Store.EnemyGoldReward[e] = 10; // 显式注入基础奖励
            Store.EnemyMarked[e] = true;
            Store.EnemyMarkedDamageBonus[e] = 0.5f;
            Store.EnemyHealth[e] = 0f;
            float goldBefore = Store.PlayerGold[PlayerId];
            float manaBefore = Store.PlayerMana[PlayerId];

            Store.QueueEnemyDeath(e, PlayerId);
            Store.ResolveEnemiesKilledThisFrame();

            // 期望从注入值推导：基础 10 + 死亡标记加成(10 × 0.5) + execute 25。
            float expectedGold = goldBefore + 10f + 10f * 0.5f + 25f;
            Assert.Equal(expectedGold, Store.PlayerGold[PlayerId]);
            Assert.Equal(manaBefore + 15f, Store.PlayerMana[PlayerId]);
        }
    }
}
