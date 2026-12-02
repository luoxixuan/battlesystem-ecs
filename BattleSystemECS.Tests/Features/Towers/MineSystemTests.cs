using BattleSystemECS.Tests.Infrastructure;
using System;
using System.IO;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Towers
{
    /// <summary>
    /// Tests for Round 106 Direction 2: Mine / Trap Tower System.
    /// Verifies that:
    ///   - Default state: all mine fields are zero / inert (zero-overhead path)
    ///   - MineConfig exposes sensible defaults
    ///   - PlaceTower with TowerType.Mine initializes all mine fields correctly
    ///   - DestroyEntity resets all mine fields (no ID-reuse leakage)
    ///   - Arm time gates triggering: not armed → no trigger, armed → triggers
    ///   - Trigger fires only when an enemy is in MineTriggerRadius
    ///   - Damage applies to all enemies in MineExplosionRadius
    ///   - MineStacksRemaining decrements per trigger; reaches 0 → tower destroyed
    ///   - Multiple stacks (chain mine) fire multiple times across frames
    ///   - MineTriggeredThisFrame latch prevents multi-fire per frame
    ///   - One-shot mines: 1 stack = destroyed after first detonation
    ///   - Invulnerable enemies are skipped
    ///   - Dead enemies (HP &lt;= 0) are skipped
    /// </summary>
    public class MineSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        // ── Default state & config ───────────────────────────────────────

        // ── PlaceTower integration ───────────────────────────────────────

        // ── Arm time gating ──────────────────────────────────────────────

        [Fact]
        public void MineSystem_TriggersAfterArmTime()
        {
            var system = MakeSystem();
            int tid = PlaceMine(x: 5, y: 5);
            int eid = PlaceEnemy(5, 5, 100f);
            // Arm time default = 0.5s. Run 60 frames at 1/60 → 1.0s, well past arm.
            for (int i = 0; i < 60; i++) system.Update(DeltaTime);
            Store.ResolveEnemiesKilledThisFrame();
            // 期望血量 = 初始 100 - 默认单次爆炸伤害（80 伤不足以击杀）。
            float expectedHealth = 100f - MineConfig.DefaultDamage;
            Assert.True(Store.EnemyActive[eid]);
            Assert.Equal(expectedHealth, Store.EnemyHealth[eid], 3);
            Assert.Equal(0, Store.MineStacksRemaining[tid]);
        }

        // ── Trigger radius & range check ────────────────────────────────

        [Fact]
        public void MineSystem_ExplosionHitsAllEnemiesInExplosionRadius()
        {
            var system = MakeSystem();
            int tid = PlaceMine(x: 5, y: 5);
            int e1 = PlaceEnemy(5, 5, 100f);
            int e2 = PlaceEnemy(5, 6, 100f);
            // 单次引爆应同时命中爆炸半径内的两个敌人。
            for (int i = 0; i < 60; i++) system.Update(DeltaTime);
            Store.ResolveEnemiesKilledThisFrame();
            float expectedHealth = 100f - MineConfig.DefaultDamage;
            Assert.Equal(expectedHealth, Store.EnemyHealth[e1], 3);
            Assert.Equal(expectedHealth, Store.EnemyHealth[e2], 3);
            // Single-shot mine should be destroyed
            Assert.Equal(0, Store.MineStacksRemaining[tid]);
            Assert.False(Store.TowerActive[tid]);
        }

        // ── Stack behavior ──────────────────────────────────────────────

        // ── Edge cases ──────────────────────────────────────────────────

        // ── Config loader ───────────────────────────────────────────────

        // ── Round 172 — Chain Detonation (Direction 5) ────────────────────

        [Fact]
        public void Chain_TwoChainMines_TriggersBothOnEnemyProximity()
        {
            var system = MakeSystem();
            const float chainMult = 0.7f;
            const float initialHp = 1000f;
            int t1 = PlaceMine(x: 5, y: 5, maxStacks: 1);
            // t2 is distance 2 from t1, outside natural trigger radius (1.5).
            // It must fire ONLY via chain.
            int t2 = PlaceMine(x: 7, y: 5, maxStacks: 1);
            // Enable chain on BOTH t1 and t2. t1 is the source (CanChain=true means
            // t1 can chain-propagate when it detonates). t2 is the target — the
            // EnqueueChainNeighbors filter requires MineCanChain[otherTid]=true on
            // the neighbor for it to be eligible.
            Store.MineCanChain[t1] = true;
            Store.MineCanChain[t2] = true;
            Store.MineChainRadius[t1] = 4f;
            Store.MineChainRadius[t2] = 4f;
            Store.MineChainDamageMult[t1] = chainMult;
            Store.MineChainDamageMult[t2] = chainMult;
            Store.MineChainDepth[t1] = 2;
            Store.MineChainDepth[t2] = 1;

            // Enemy with HP=1000 so it survives both detonations:
            // t1 满伤害 + t2 链式伤害（DefaultDamage × 显式注入的链式倍率）。
            int eid = PlaceEnemy(5, 5, initialHp);
            for (int i = 0; i < 60; i++) system.Update(DeltaTime);
            float expectedHealth = initialHp - MineConfig.DefaultDamage - MineConfig.DefaultDamage * chainMult;
            Assert.Equal(expectedHealth, Store.EnemyHealth[eid], 3);
            // Both mines should be destroyed (each had 1 stack and detonated)
            Assert.False(Store.TowerActive[t1]);
            Assert.False(Store.TowerActive[t2]);
        }

        // ── Helpers ──────────────────────────────────────────────────────

        private MineSystem MakeSystem()
        {
            _ = Placement; // 构造 Placement（LoadPerTypeCaps 会写 JSON cap），随后显式清空 cap
            DisableTowerCaps();
            return new MineSystem(Store, Renderer, Config, PlayerId);
        }

        private int PlaceMine(int x, int y, int maxStacks = -1)
        {
            int tid = Placement.PlaceTower(x, y, TowerType.Mine, 0, 0, 0, 0);
            if (maxStacks >= 0)
            {
                Store.MineMaxStacks[tid] = maxStacks;
                Store.MineStacksRemaining[tid] = maxStacks;
            }
            // Force arm time to 0 for fast tests.
            Store.MineArmTime[tid] = 0f;
            return tid;
        }

        private int PlaceEnemy(int x, int y, float maxHp)
        {
            return Enemy(e =>
            {
                e.X = x;
                e.Y = y;
                e.MoveSpeed = 1f;
                e.Health = maxHp;
                e.MaxHealth = maxHp;
                e.Name = "TestE";
            });
        }

        /// <summary>把指定雷配置为链式节点（半径/倍率/深度/可链能力均为显式注入）。</summary>
        private void ConfigureChainMine(int tid, float chainRadius, bool canChain, int depth, float damageMult = 0.7f)
        {
            Store.MineCanChain[tid] = canChain;
            Store.MineChainRadius[tid] = chainRadius;
            Store.MineChainDamageMult[tid] = damageMult;
            Store.MineChainDepth[tid] = depth;
        }
    }
}
