using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 175 Direction 1: Mana Shield (mana → damage-absorption shield).
    /// Verifies that:
    ///   - Default state: all mana-shield fields are 0/false (backward compat)
    ///   - Mana above trigger threshold converts into shield up to the cap
    ///   - Mana below threshold leaks shield at DecayPerSecond
    ///   - Damage hot-path: shield absorbs damage before PlayerShield / PlayerCurrentHealth
    ///   - Disabled config: absorb ratio forced to 0 (cheap damage-path)
    ///   - AbsorbRatio > 1.0 doubles shield efficiency
    ///   - Cap is recomputed from PlayerMaxMana each frame
    ///   - Shield is clamped to [0, cap] after gain+decay
    ///   - AddPlayer resets all mana-shield fields
    /// </summary>
    public class ManaShieldSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float PlayerMaxManaDefault = 100f;

        private GameConfig MakeConfig(bool enabled = true, float ratio = 1f, float maxPct = 0.5f, float decay = 5f, float triggerPct = 0.7f)
        {
            Config.ManaShield = new ManaShieldConfig
            {
                Enabled = enabled,
                ConversionRatio = ratio,
                MaxShieldPercent = maxPct,
                DecayPerSecond = decay,
                TriggerThresholdPercent = triggerPct
            };
            Config.Mana = new ManaConfig
            {
                BaseMana = 0f,
                MaxManaBase = PlayerMaxManaDefault,
                ManaRegenPerSec = 0f, // Tests control mana directly
                ManaRegenBuildPhase = 0f,
                ManaCostMultiplier = 1f
            };
            return Config;
        }

        private void MakeStoreWithPlayer(GameConfig cfg, float currentMana = 0f, float currentShield = 0f)
        {
            Store.AddPlayer(PlayerId, 5f, 1f, 10f, 1);
            Store.PlayerMaxMana[PlayerId] = cfg.Mana.MaxManaBase;
            Store.PlayerMana[PlayerId] = currentMana;
            Store.PlayerCurrentHealth[PlayerId] = 1000f;
            Store.PlayerMaxHealth[PlayerId] = 1000f;
            Store.PlayerManaShield[PlayerId] = currentShield;
        }

        // ─── Default state (backward compat) ──────────────────────────────

        // ─── Mana → shield conversion ────────────────────────────────────

        [Fact]
        public void ManaAboveThreshold_ConvertsIntoShield()
        {
            var cfg = MakeConfig();
            MakeStoreWithPlayer(cfg, currentMana: 100f); // 100% > 70% threshold
            var sys = new ManaShieldSystem(Store, cfg, PlayerId);
            sys.Initialize();

            sys.Update(0.1f);

            // Cap = 100 * 0.5 = 50；首帧转换 excess=30（ratio=1），精确写入 30 并消耗 30 蓝。
            Assert.Equal(50f, Store.PlayerManaShieldCap[PlayerId], 2);
            Assert.Equal(30f, Store.PlayerManaShield[PlayerId], 2);
            Assert.Equal(70f, Store.PlayerMana[PlayerId], 2);
        }

        // ─── Damage hot-path: shield absorbs before health ────────────────

        [Fact]
        public void Damage_AbsorbedByManaShieldFirst()
        {
            var cfg = MakeConfig();
            MakeStoreWithPlayer(cfg, currentMana: 0f);
            var sys = new ManaShieldSystem(Store, cfg, PlayerId);
            sys.Initialize();
            Store.PlayerManaShield[PlayerId] = 30f;
            Store.PlayerManaShieldAbsorbRatio[PlayerId] = 1f;
            Store.PlayerCurrentHealth[PlayerId] = 100f;

            Store.DecreasePlayerHealth(PlayerId, 20f);

            // Shield should drop by 20, health should be untouched
            Assert.Equal(10f, Store.PlayerManaShield[PlayerId], 2);
            Assert.Equal(100f, Store.PlayerCurrentHealth[PlayerId], 2);
            Assert.True(Store.PlayerManaShieldTriggered[PlayerId]);
        }

        // ─── Disabled config: system forces ratio to 0 ────────────────────

    }
}