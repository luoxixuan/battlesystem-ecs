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
    /// Tests for Round 119 Direction 3: Boss Phase Minion Summon.
    /// Verifies that:
    ///   - Default state: all minion fields are inert (no spawn when not configured)
    ///   - Reset on DestroyEntity clears minion fields (no ID-reuse leakage)
    ///   - SetEnemyPhaseMinion clamps count to [0, BOSS_PHASE_SUMMON_CAP] and typeId to [-1, +inf)
    ///   - Boundary-safe accessors return -1/0 for invalid (enemyId, phase)
    ///   - BossPhaseDef.MinionTypeId / MinionCount defaults are 0 (opt-out)
    ///   - GameConfig.GetMonsterConfigByTypeId returns null for out-of-range typeId
    ///   - WaveSpawningSystem.SpawnMinionNearPosition with count=0 returns 0 without spawning
    ///   - WaveSpawningSystem.SpawnMinionNearPosition with invalid typeId returns 0 without spawning
    ///   - WaveSpawningSystem.SpawnMinionNearPosition spawns N enemies at ring positions
    ///   - Minion cap BOSS_PHASE_SUMMON_CAP = 8 (sanity)
    ///   - Phase firing with MinionTypeId=-1 and MinionCount=0 does NOT push a minion event
    ///   - EnemyAISystem.PhaseMinionDrainCount is 0 when no phases fire
    ///   - EnemyAISystem drain works even when _waveSpawningSystem is null (count tracked, no spawn)
    /// </summary>
    public class BossPhaseMinionSpawnTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        /// <summary>文件内共享构造：基类 Store + 最小 GameConfig + EnemyAISystem（含 EnemyAbilitySystem）。</summary>
        private EnemyAISystem CreateAi()
        {
            var ability = new EnemyAbilitySystem(Store, Renderer, PlayerId, Config);
            var ai = new EnemyAISystem(Store, Renderer, PlayerId, Config, ability);
            // 玩家放在远处，让无行为树的敌人走 move 回退分支，避免意外攻击事件。
            Store.PositionX[PlayerId] = 500f;
            Store.PositionY[PlayerId] = 500f;
            return ai;
        }

        // ── Default state & constants ─────────────────────────────────────

        // ── Setter clamping ────────────────────────────────────────────────

        [Fact]
        public void SetEnemyPhaseMinion_ClampsCountToCap()
        {
            int eid = 0;
            // Try to set 100 — must clamp to BOSS_PHASE_SUMMON_CAP (8)
            Store.SetEnemyPhaseMinion(eid, 0, /*typeId*/ 5, /*count*/ 100);
            Assert.Equal(5, Store.GetEnemyPhaseMinionTypeId(eid, 0));
            Assert.Equal(ComponentStore.BOSS_PHASE_SUMMON_CAP, Store.GetEnemyPhaseMinionCount(eid, 0));
        }

        // ── Getter boundary safety ─────────────────────────────────────────

        // ── Reset on DestroyEntity (ID-reuse safety) ───────────────────────

        // ── GameConfig.GetMonsterConfigByTypeId ───────────────────────────

        // ── WaveSpawningSystem.SpawnMinionNearPosition ────────────────────

        [Fact]
        public void SpawnMinionNearPosition_PlacesMinionsAtRing()
        {
            Config.MonsterTypes.Add(new MonsterConfig { Type = "Minion", Health = 30, MaxHealth = 30, Damage = 1, MoveSpeed = 1f });
            var wave = new WaveSpawningSystem(Store, Renderer, Config);
            wave.SetLevel(1);

            const float centerX = 5f;
            const float centerY = 10f;
            int spawned = wave.SpawnMinionNearPosition(0, 4, centerX, centerY);
            Assert.Equal(4, spawned);

            // All 4 spawned enemies must be at radius 1.5 (SummonRingRadius) from the center.
            const float SummonRingRadius = 1.5f;
            const float tolerance = 0.01f;
            var activeIds = Store.GetCachedActiveEnemyIds();
            int matched = 0;
            for (int i = 0; i < activeIds.Count; i++)
            {
                int id = activeIds[i];
                float dx = Store.PositionX[id] - centerX;
                float dy = Store.PositionY[id] - centerY;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                if (Math.Abs(dist - SummonRingRadius) < tolerance)
                    matched++;
            }
            // 4 个生成物都必须落在半径 1.5 的圆环上（同一中心、无历史敌人干扰）。
            Assert.Equal(4, matched);
        }

        // ── EnemyAISystem drain semantics ─────────────────────────────────

        [Fact]
        public void SetWaveSpawningSystem_WiredReference_SpawnsPhaseMinionsOnDrain()
        {
            // 注入引用后必须产生真实可观察行为：阶段触发 → drain 调用 wave → 生成 minions。
            Config.MonsterTypes.Add(new MonsterConfig
            {
                Type = "PhaseMinion",
                Health = 30,
                MaxHealth = 30,
                Damage = 1,
                MoveSpeed = 1f,
            });
            int minionTypeId = Config.MonsterTypes.Count - 1;
            var ai = CreateAi();
            var wave = new WaveSpawningSystem(Store, Renderer, Config);
            wave.SetLevel(1);

            ai.SetWaveSpawningSystem(wave);
            ai.SetWaveSpawningSystem(wave); // 重复注入应幂等

            // 配置阶段 0（阈值 0.9 + minion 召唤 3）并强制行为树返回 charge_attack。
            int boss = Store.AddEnemy(3f, 3f, 1f, 100f, 100f, 5f, 10, 1, "Boss");
            Store.EnemyHealth[boss] = 50f;   // 50/100 = 0.5 < 0.9，满足阶段触发条件
            Store.EnemyMaxHealth[boss] = 100f;
            Store.EnemyPhaseCount[boss] = 1;
            int bossIdx = 0 * ComponentStore.MAX_ENTITIES + boss;
            Store.EnemyPhaseThresholdsFlat[bossIdx] = 0.9f;
            Store.EnemyPhaseSpeedMults[bossIdx] = 1.5f;
            Store.EnemyPhaseDamageMults[bossIdx] = 2f;
            Store.SetEnemyPhaseMinion(boss, 0, minionTypeId, 3);
            var actionNode = new BTCachedNode
            {
                Id = "charge",
                Type = BTNodeType.Action,
                Action = "charge_attack",
                PrecomputedActionEnum = EnemyActionType.ChargeAttack,
                Children = Array.Empty<int>(),
            };
            Store.EnemyBehaviorTree[boss] = new BTCachedTree
            {
                MonsterType = "Boss",
                Root = actionNode,
                Nodes = new[] { actionNode },
            };
            int activeBefore = Store.GetCachedActiveEnemyIds().Count;

            ai.SetTurn(1, DeltaTime);
            ai.Update();

            Assert.Equal(1, ai.PhaseMinionDrainCount);
            Assert.Equal(3, ai.PhaseMinionSpawnedCount);
            Assert.Equal(activeBefore + 3, Store.GetCachedActiveEnemyIds().Count);
            Assert.NotEqual(0, Store.EnemyPhaseFiredMask[boss] & 1);
        }
    }
}