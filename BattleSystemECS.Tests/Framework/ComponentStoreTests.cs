using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Tests.Infrastructure;
using BattleSystemECS.Components;
using BattleSystemECS.Core;

namespace BattleSystemECS.Tests.Framework
{
    public class ComponentStoreTests : BattleTestBase
    {
        // ─── Bug#30: DestroyEntity 必须从 ActiveTowerIds 移除 ─────────────────

        // ─── Bug#11: DestroyEntity 从 ActiveEnemyIds 移除 ───────────────────────

        // ─── Bug#21: GetAllActiveEnemyIds 返回防御性副本 ───────────────────────

        // ─── AddEnemy / CreateEntity 失败路径 ─────────────────────────────────

        [Fact]
        public void CreateEntity_Exhausted_ReturnsNegativeOne()
        {
            int created = 0;
            while (Store.CreateEntity() != -1) created++;
            Assert.True(created > 0);
            Assert.Equal(-1, Store.CreateEntity());
        }

        // ─── 回归：实体池耗尽后 AddEnemy 必须返回 -1，且不得用 -1 索引访问任何数组 ──
        // 与 CreateEntity 耗尽用例走同一生产路径（AddEnemy 内部先调 CreateEntity），
        // 因此删除原 AddEnemy_DoesNotCrashOnNegativeEntityId 冗余用例，只保留一个有真实断言的版本。
        // ─── Bug 回归：元素状态必须在销毁时清除（ID 复用泄漏）─────────────────
        // EnemyElementStatus / EnemyElementTimer 的生产写入者是
        // DamageResolver 的破盾路径与 TowerAttackSystem 的附魔路径，但唯一的
        // 衰减/清除逻辑在 ElementalReactionSystem —— 该系统从未被构造（全库
        // `new ElementalReactionSystem(` 0 次）。所以若 DestroyEntity 不清，
        // 回收 id 会永久带着上一任的元素位，而 TowerAttackSystem 的元素亲和
        // 加成（活跃读者，Data/Towers/tower_elemental_affinity.json）会据此
        // 给新敌人白送一份伤害倍率。

        // ─── Bug 回归：破盾队列必须按帧清空（无界增长）─────────────────────
        // DamageResolver 每次破元素盾就往 _pendingShieldBreaks 追加一个 id，
        // 而唯一的消费者（含 Clear）在 ElementalReactionSystem —— 该系统从未被
        // 构造，所以这个 List 在整个会话里只增不减。生产数据确实走到这条路：
        // monster_shield.json / monster_enforcer.json 都带 Shield + ShieldElement，
        // 由 WaveSpawningSystem:993-1001 接线。修复在 BeginFrame 按帧清空，
        // 保持"每帧队列"语义（将来接上消费者仍能看到本帧的全部追加）。

        /// <summary>破元素盾会入队，且 BeginFrame 必须清空该队列。</summary>
        /// <summary>多帧连续破盾不得让队列无界增长。</summary>
        [Fact]
        public void PendingShieldBreaks_DoesNotGrowAcrossFrames()
        {
            Player(); // 伤害来源（DamageResolver 需要玩家实体）
            for (int frame = 0; frame < 5; frame++)
            {
                Store.BeginFrame();
                int eid = MakeElementShieldedEnemy();
                DamageEnemy(eid, 50f, ElementType.Fire);
                // 每帧只应留下本帧这一条，而不是累积 frame+1 条
                Assert.Single(Store.PendingShieldBreaks);
                Store.DestroyEntity(eid);
            }
        }

        /// <summary>带元素盾（Fire 盾 / 破盾附 Ice）的敌人，血量足以存活破盾伤害。</summary>
        private int MakeElementShieldedEnemy()
        {
            int eid = Store.AddEnemy(0f, 0f, 1f, 500f, 500f, 5f, 10, 1, "Shielded", 0f, shield: 20f);
            Store.EnemyShieldType[eid] = ElementType.Fire;
            Store.EnemyShieldBreakReaction[eid] = ElementType.Ice;
            Store.EnemyShieldBreakElementDuration[eid] = 2f;
            return eid;
        }

        // ─── Bug 回归：塔的时空 / 巡逻 / 选中字段必须在销毁时重置 ─────────────
        // RemoveTower 清 208 个塔字段，DestroyEntity 的塔分支只清 89 个，差集 150。
        // 其中 140 个由 AddTower 重新初始化（照抄 RemoveTower 会白写 140 次），
        // 真正的 ID 复用面就是下面这 9 个：既不在此清、也不在 AddTower 初始化。
        // 目前是防御性修复 —— 它们的写入者被 tc.IsChronoTower / tc.IsMobile 门控，
        // 而 shipped Data/Towers/*.json 没有任何一个设这两个键。
        // 关键点：默认值必须与 RemoveTower 一致，尤其
        // TowerPatrolAttackSpeedPenalty 是攻速乘数，必须是 1f 而不是 0f
        // （写 0f 会让回收槽位的塔永远打不出攻击）。

        /// <summary>攻速惩罚是乘数：重置值必须为 1f（中性），0f 会让回收塔无法攻击。</summary>
        [Fact]
        public void DestroyEntity_ResetsPatrolPenaltyToNeutralMultiplier()
        {
            int tid = RawTower(4, 4);
            Store.TowerPatrolAttackSpeedPenalty[tid] = 0.75f;

            Store.DestroyEntity(tid);

            Assert.Equal(1f, Store.TowerPatrolAttackSpeedPenalty[tid]);
        }

        /// <summary>DestroyEntity 与 RemoveTower 对这 9 个字段的重置值必须一致。</summary>
    }
}
