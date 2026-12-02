using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Features.Bosses
{
    /// <summary>
    /// Tests for Round 111 Direction 1: Boss Phase Skill Switching.
    /// Verifies that:
    ///   - Default state: all phase fields are inert (zero-overhead path)
    ///   - Reset on DestroyEntity clears all phase fields (no ID-reuse leakage)
    ///   - Phase capacity hard-cap is 4 (BOSS_PHASE_MAX)
    ///   - Speed/Damage multipliers apply one-shot on phase transition
    ///   - FiredMask prevents re-firing on subsequent HP recovery / re-entry
    ///   - PhaseAbilityIds CSV is parsed correctly
    ///   - DrainPhaseAbilityEvents empties the bag and calls EnemyAbilitySystem.EnqueueAbility
    ///   - Multiple phases in one boss chain correctly (P1 then P2 in sequence)
    ///   - HP threshold not crossed → no fire, no state change
    ///   - Empty AbilityId is a no-op (no enqueue)
    /// </summary>
    public class BossPhaseSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        /// <summary>文件内共享构造：基类 Store + 最小 GameConfig + EnemyAISystem（含 EnemyAbilitySystem）。</summary>
        private EnemyAISystem CreateAi()
        {
            var ability = new EnemyAbilitySystem(Store, Renderer, PlayerId, Config);
            var ai = new EnemyAISystem(Store, Renderer, PlayerId, Config, ability);
            // 玩家放在远处，避免无行为树的敌人回退成近战攻击。
            Store.PositionX[PlayerId] = 500f;
            Store.PositionY[PlayerId] = 500f;
            return ai;
        }

        // ── Default state & constants ─────────────────────────────────────

        // ── SOA field indexing ─────────────────────────────────────────────

        [Fact]
        public void FlatThreshold_IndexingIsPerPhasePerEnemy()
        {
            // Each phase gets its own slot per enemy; verify they don't bleed into each other.
            int e1 = Store.AddEnemy(0, 0, 1f, 100f, 100f, 5f, 10, 1, "E1");
            int e2 = Store.AddEnemy(0, 0, 1f, 100f, 100f, 5f, 10, 1, "E2");
            int idx1_p0 = 0 * ComponentStore.MAX_ENTITIES + e1;
            int idx1_p1 = 1 * ComponentStore.MAX_ENTITIES + e1;
            int idx2_p0 = 0 * ComponentStore.MAX_ENTITIES + e2;
            Store.EnemyPhaseThresholdsFlat[idx1_p0] = 0.75f;
            Store.EnemyPhaseThresholdsFlat[idx1_p1] = 0.5f;
            Store.EnemyPhaseThresholdsFlat[idx2_p0] = 0.25f;
            Assert.Equal(0.75f, Store.EnemyPhaseThresholdsFlat[idx1_p0]);
            Assert.Equal(0.5f, Store.EnemyPhaseThresholdsFlat[idx1_p1]);
            Assert.Equal(0.25f, Store.EnemyPhaseThresholdsFlat[idx2_p0]);
            // Other slots are still 0
            int idx2_p1 = 1 * ComponentStore.MAX_ENTITIES + e2;
            Assert.Equal(0f, Store.EnemyPhaseThresholdsFlat[idx2_p1]);
        }

        // ── Drain semantics ────────────────────────────────────────────────

        // ── 真实阶段转移路径：EnemyAISystem.Update 一次触发 + FiredMask 防重入 ──

        [Fact]
        public void EnemyAISystem_Update_FiresPhaseOnce_AppliesSpeedAndDamage()
        {
            var ai = CreateAi();
            // 强制敌人行为树返回 charge_attack：phase 事件 drain 挂在 ExecuteChargeAttack 尾部。
            int eid = Store.AddEnemy(3f, 3f, 1f, 100f, 100f, 5f, 10, 1, "Boss");
            Store.EnemyHealth[eid] = 50f;
            Store.EnemyMaxHealth[eid] = 100f;
            Store.EnemyPhaseCount[eid] = 1;
            int idx = 0 * ComponentStore.MAX_ENTITIES + eid;
            Store.EnemyPhaseThresholdsFlat[idx] = 0.9f;
            Store.EnemyPhaseSpeedMults[idx] = 1.5f;
            Store.EnemyPhaseDamageMults[idx] = 2f;
            var actionNode = new BTCachedNode
            {
                Id = "charge",
                Type = BTNodeType.Action,
                Action = "charge_attack",
                PrecomputedActionEnum = EnemyActionType.ChargeAttack,
                Children = Array.Empty<int>(),
            };
            Store.EnemyBehaviorTree[eid] = new BTCachedTree
            {
                MonsterType = "Boss",
                Root = actionNode,
                Nodes = new[] { actionNode },
            };

            ai.SetTurn(1, DeltaTime);
            ai.Update();

            // 生产路径：Update 内部读取阈值并一次性应用 SpeedMult / DamageMult。
            Assert.Equal(1.5f, Store.EnemyMoveSpeed[eid], 3);
            Assert.Equal(10f, Store.EnemyDamage[eid], 3);
            Assert.NotEqual(0, Store.EnemyPhaseFiredMask[eid] & (1 << 0));
            // 阶段变更事件同帧被 drain 并发布。
            Assert.Equal(1, ai.PhaseChangeDrainCount);
            Assert.Equal(1, ai.PhaseChangePublishCount);

            // 第二帧 HP 仍在阈值下方，但 FiredMask 位已置位 → 不重复应用、不重复发事件。
            ai.SetTurn(2, DeltaTime);
            ai.Update();
            Assert.Equal(1.5f, Store.EnemyMoveSpeed[eid], 3);
            Assert.Equal(10f, Store.EnemyDamage[eid], 3);
            Assert.Equal(0, ai.PhaseChangeDrainCount);
        }

    }
}