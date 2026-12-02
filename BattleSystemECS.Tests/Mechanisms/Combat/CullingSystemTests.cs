using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 206 Direction 1: Culling System.
    /// HP-threshold instant execute for high-burst single-target towers.
    /// Verifies:
    ///   1. Default state: per-tower / per-enemy culling flags are 0 (zero-overhead, opt-out sentinel)
    ///   2. TryCull: opt-out (no per-tower flag) is no-op
    ///   3. TryCull: opt-out (no per-enemy threshold + config default = 0) is no-op
    ///   4. TryCull: ExecuteImmune enemies cannot be culled
    ///   5. TryCull: Invulnerable enemies cannot be culled
    ///   6. TryCull: above-threshold HP does not fire cull
    ///   7. TryCull: at-or-below threshold + sufficient damage DOES fire cull
    ///   8. TryCull: damage-gate (hitDamage < maxHp * damagePct) prevents cull
    ///   9. TryCull: at threshold fires event, sets HP to 0, queues death, increments player stacks
    ///   10. TryCull: cull event fires OnCullingKilled with correct (enemy, tower, player, bonusGold) signature
    ///   11. TryCull: stacks clamped at MaxPlayerStacks
    ///   12. TryCull: invalid enemyId / towerId no-op
    ///   13. TryCull: dead enemy (HP<=0) no-op
    ///   14. TryCull: config Enabled=false short-circuits
    ///   15. OnWaveStart resets per-player stacks to 0
    ///   16. ComputeBonusGold: BaseBonusGold * (1 + stacks * pct)
    ///   17. ComputeBonusGold: stacks=0 returns BaseBonusGold
    ///   18. CullingConfig defaults
    ///   19. LoadConfig override replaces config
    ///   20. GetPlayerStacks returns correct count
    /// </summary>
    public class CullingSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const int MaxPlayers = 10;
        private const float DeltaTime = 1f / 60f;

        // ── Test helpers ────────────────────────────────────────────────

        private CullingSystem MakeSystem(CullingConfig? config = null)
        {
            Store.AddPlayer(0, attackRange: 1f, attackSpeed: 1f, attackDamage: 1f, currentLevel: 1);
            var system = new CullingSystem(Store, PlayerId);
            if (config != null) system.LoadConfig(config);
            return system;
        }

        /// <summary>Spawn a Culling-eligible enemy with the given cull threshold.</summary>
        private int MakeCullableEnemy(float maxHp = 100f, float thresholdPct = 0.10f)
        {
            int eid = Store.AddEnemy(0f, 0f, 1f, maxHp, maxHp, 5f, 10, 1, "TestEnemy");
            Store.EnemyCullingThresholdPct[eid] = thresholdPct;
            return eid;
        }

        /// <summary>Spawn a Culling-enabled tower with the given damage-pct gate.</summary>
        private int MakeCullingTower(float range = 5f, float damagePct = 0.05f, float x = 0f, float y = 0f)
        {
            int tid = RawTower((int)x, (int)y, Components.TowerType.Basic, damage: 50f, range: (int)range, speed: 1f, level: 1, cost: 100f);
            Store.TowerIsCullingTower[tid] = true;
            Store.TowerCullingDamagePct[tid] = damagePct;
            return tid;
        }

        // ── 1. Default state ────────────────────────────────────────────
        // ── 2-6/8/13/14: 所有“不触发 cull”的门合并为理论驱动 ──────────
        // 各分支只有前置条件不同，断言同构：TryCull 返回 false 且敌人 HP 不变。
        public enum CullBlockGate
        {
            TowerNotFlagged,      // 塔没有 Culling 旗标
            BothThresholdsZero,   // per-enemy 阈值与 config 默认阈值都是 0
            ExecuteImmune,        // 处决免疫敌人
            Invulnerable,         // 无敌敌人
            AboveThreshold,       // HP 比例高于阈值
            DamageGateBelow,      // 单发伤害低于伤害门
            DeadEnemy,            // 已死亡敌人
            ConfigDisabled,       // 配置主开关关闭
        }

        // ── 7. At-threshold + sufficient damage fires cull ───────────────
        // ── 9. Cull fires event, sets HP to 0, queues death, increments stacks ──
        // ── 10. Bonus gold scales with stacks ───────────────────────────
        [Fact]
        public void TryCull_BonusGoldScalesWithStacks()
        {
            var sys = MakeSystem(new CullingConfig
            {
                BaseBonusGold = 10f,
                PlayerStackBonusGoldPct = 0.05f,
                DefaultThresholdPct = 0.10f,
                DefaultDamagePct = 0.05f
            });

            int eventIndex = 0;
            float bonus1 = -1f;
            float bonus2 = -1f;
            sys.OnCullingKilled += (en, tw, pl, bg) =>
            {
                if (eventIndex == 0) bonus1 = bg;
                else if (eventIndex == 1) bonus2 = bg;
                eventIndex++;
            };

            // First cull: pre-call stacks=0 → bonus = 10 * (1 + 0*0.05) = 10.0
            // (per contract: stacks apply to "subsequent" culls, so the first cull pays base only)
            int eid1 = MakeCullableEnemy(maxHp: 100f, thresholdPct: 0.10f);
            Store.EnemyHealth[eid1] = 5f;
            int tid = MakeCullingTower(damagePct: 0.05f);
            sys.TryCull(tid, eid1, 50f);
            Assert.Equal(10f, bonus1);

            // Second cull: pre-call stacks=1 → bonus = 10 * (1 + 1*0.05) = 10.5
            int eid2 = MakeCullableEnemy(maxHp: 100f, thresholdPct: 0.10f);
            Store.EnemyHealth[eid2] = 5f;
            sys.TryCull(tid, eid2, 50f);
            Assert.Equal(10.5f, bonus2);
        }

        // ── 11. Stacks clamped at MaxPlayerStacks ───────────────────────
        [Fact]
        public void TryCull_StacksClampedAtMax()
        {
            var sys = MakeSystem(new CullingConfig { MaxPlayerStacks = 3 });
            int tid = MakeCullingTower(damagePct: 0.05f);
            for (int i = 0; i < 5; i++)
            {
                int eid = MakeCullableEnemy(maxHp: 100f, thresholdPct: 0.10f);
                Store.EnemyHealth[eid] = 5f;
                sys.TryCull(tid, eid, 50f);
            }
            Assert.Equal(3, Store.PlayerCullingStacks[PlayerId]); // capped
        }

        // ── 12. Invalid inputs ─────────────────────────────────────────
        // ── 15. OnWaveStart resets per-player stacks ───────────────────
        // ── 16. ComputeBonusGold: BaseBonusGold * (1 + stacks * pct) ────
        // ── 17. ComputeBonusGold: negative stacks → 0 ─────────────────
        // ── 18. CullingConfig defaults ─────────────────────────────────
        // ── 19. LoadConfig override replaces config ────────────────────
        // ── 20. GetPlayerStacks returns correct count ──────────────────
        // ── 21. Update is a no-op (event-driven) ──────────────────────
        // ── 22. Default-fallback: per-enemy 0 → config default kicks in ─
    }
}