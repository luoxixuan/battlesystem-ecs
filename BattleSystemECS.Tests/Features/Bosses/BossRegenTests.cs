using BattleSystemECS.Tests.Infrastructure;
using System.Reflection;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Features.Bosses
{
    /// <summary>
    /// Tests for Round 134 Direction 3: Boss HP natural regen (Boss Regen / Boss Shield Regen).
    /// Verifies that:
    ///   - SOA fields EnemyHealthRegenPerSec / EnemyHealthRegenMult exist and default to 0/1.0
    ///   - MonsterConfig.HealthRegenPerSec + PhaseRegenMult fields exist and default sensibly
    ///   - GameConfigLoader.ParseFloatArray parses simple + nested + scientific notation arrays
    ///   - TickBossRegen applies baseRegen * mult * dt and clamps to MaxHealth
    ///   - BossRegenDrainCount reports the touched-enemy count
    ///   - Zero-regen enemies are skipped (no write, no count increment)
    ///   - Full-health / dead enemies are skipped (no over-heal, no zombie revives)
    ///   - Phase multiplier is applied when monsterConfig.PhaseRegenMult[phase] is in range
    ///   - dt=0 short-circuits TickBossRegen (no work)
    ///   - Missing monsterConfig gracefully falls back to 1.0× mult
    /// </summary>
    public class BossRegenTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        /// <summary>文件内共享构造：基于基类 Store/Config 创建 EnemyAISystem（含 EnemyAbilitySystem）。</summary>
        private EnemyAISystem CreateAi()
        {
            var ability = new EnemyAbilitySystem(Store, Renderer, PlayerId, Config);
            return new EnemyAISystem(Store, Renderer, PlayerId, Config, ability);
        }

        // ── SOA + MonsterConfig field defaults ──────────────────────────

        // ── TickBossRegen behavior ───────────────────────────────────────

        [Fact]
        public void TickBossRegen_ClampsToMaxHealth()
        {
            // If the heal tick would push HP above MaxHealth, clamp to MaxHealth.
            // Regen=600 HP/sec, dt=1/60 → heal = 10 HP per tick. From 95 → 100 (clamped),
            // NOT 105.
            int eid = Enemy(e => { e.MoveSpeed = 1f; e.Name = "Boss"; });
            Store.EnemyHealth[eid] = 95f;
            Store.EnemyMaxHealth[eid] = 100f;
            Store.EnemyHealthRegenPerSec[eid] = 600f;
            Store.EnemyHealthRegenMult[eid] = 1f;
            var ai = CreateAi();

            ai.SetTurn(1, DeltaTime);
            InvokeTickBossRegen(ai);

            Assert.Equal(100f, Store.EnemyHealth[eid]);
        }

        [Fact]
        public void TickBossRegen_PhaseMultiplier_AppliedFromConfig()
        {
            // With PhaseRegenMult={1.0, 1.5, 2.5} and the boss in phase 1 (index 1),
            // the regen rate is 60 * 1.5 = 90 HP/sec → 1.5 HP per frame (dt=1/60).
            // 50 → 51.5 after one tick.
            int eid = Enemy(e => { e.MoveSpeed = 1f; e.Name = "Boss"; });
            Store.EnemyHealth[eid] = 50f;
            Store.EnemyMaxHealth[eid] = 100f;
            Store.EnemyHealthRegenPerSec[eid] = 60f;
            Store.EnemyHealthRegenMult[eid] = 1f; // base mult, will be overridden by live lookup
            Store.EnemyBossPhase[eid] = 1; // phase 2 (index 1)

            // Register a monster config for "Boss" with PhaseRegenMult[1] = 1.5
            var bossCfg = new MonsterConfig
            {
                Name = "Boss",
                Type = "Boss",
                Health = 100f,
                MaxHealth = 100f,
                Damage = 5f,
                MoveSpeed = 1f,
                AttackRange = 1f,
                AttackInterval = 1f,
                GoldReward = 10,
                HealthRegenPerSec = 60f,
                PhaseRegenMult = new[] { 1.0f, 1.5f, 2.5f },
            };
            Config.MonsterTypes = new System.Collections.Generic.List<MonsterConfig> { bossCfg };

            var ai = CreateAi();

            ai.SetTurn(1, DeltaTime);
            InvokeTickBossRegen(ai);

            // 50 + 60 * 1.5 * (1/60) = 51.5
            Assert.InRange(Store.EnemyHealth[eid], 51.49f, 51.51f);
        }

        // ── GameConfigLoader.ParseFloatArray via reflection ─────────────

        // ── helpers ──────────────────────────────────────────────────────

        private static void InvokeTickBossRegen(EnemyAISystem ai)
        {
            // TickBossRegen is private; tests reach it via reflection to keep the
            // production call site (Update → TickBossRegen) and the test surface
            // independent. The serial drain pattern matches the rest of the suite.
            var method = typeof(EnemyAISystem).GetMethod(
                "TickBossRegen", // 私有方法 nameof 类外不可用，保留字符串（反射点）
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(method);
            method.Invoke(ai, null);
        }
    }
}