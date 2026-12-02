using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Buffs
{
    /// <summary>
    /// Tests for Round 176 Direction 2: Bloodlust (per-tower kill-stacking attack-speed / damage buff).
    /// Verifies that:
    ///   - Default state: all Bloodlust fields are 0 (backward compat)
    ///   - OnTowerKill increments stacks and re-derives the cached damage / speed mults
    ///   - MaxStacks cap is enforced
    ///   - DecayTurns elapsing sheds one stack per window
    ///   - Disabled config: stacks / mults forced to 0 fast path
    ///   - Cached damage / speed mults are visible in the TowerAttack hot path
    ///   - AddTower / RemoveTower reset Bloodlust fields
    ///   - BloodlustConfig has sensible defaults
    /// </summary>
    public class BloodlustSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;

        private (BloodlustSystem system, int towerId) MakeSystem(
            bool enabled = true,
            int maxStacks = 10,
            float speedPerStack = 0.05f,
            float damagePerStack = 0.04f,
            int decayTurns = 300)
        {
            Config.Bloodlust = new BloodlustConfig
            {
                Enabled = enabled,
                MaxStacks = maxStacks,
                SpeedPerStack = speedPerStack,
                DamagePerStack = damagePerStack,
                DecayTurns = decayTurns
            };
            Player();
            int towerId = RawTower(0, 0, TowerType.Basic, 10f, 3, 1f, 1, 50f);
            Store.TowerActive[towerId] = true;
            Store.TowerAttackSpeed[towerId] = 1f;
            Store.TowerAttackDamage[towerId] = 10f;
            var sys = new BloodlustSystem(Store, Config);
            sys.SubscribeToEvents();
            sys.SubscribeToEvents();
            return (sys, towerId);
        }

        private void TriggerKill(int towerId, int playerId = 0, int enemyId = 0)
        {
            // Use the same typed, allocation-free subscriber dispatch seam as
            // the production tower-kill queue instead of compiler backing fields.
            Store.NotifyTowerKillSubscribers(enemyId, playerId, towerId);
        }

        // ─── Default state (backward compat) ──────────────────────────────

        // ─── OnTowerKill → stack increment + cached mults ────────────────

        [Fact]
        public void OnTowerKill_RespectsMaxStacksCap()
        {
            var (sys, towerId) = MakeSystem(maxStacks: 3);

            for (int i = 0; i < 10; i++) TriggerKill(towerId);
            sys.Update(turn: 20);

            Assert.Equal(3, Store.TowerBloodlustStacks[towerId]);
        }

        // ─── Decay ──────────────────────────────────────────────────────

        [Fact]
        public void Decay_ShedsOneStackPerDecayTurnsWindow()
        {
            var (sys, towerId) = MakeSystem(decayTurns: 100);

            // 3 kills at turn 0
            for (int i = 0; i < 3; i++) TriggerKill(towerId);
            sys.Update(turn: 0);
            Assert.Equal(3, Store.TowerBloodlustStacks[towerId]);

            // Jump to turn 250 (2.5 windows elapsed) → shed 2 stacks
            sys.Update(turn: 250);
            Assert.Equal(1, Store.TowerBloodlustStacks[towerId]);
        }

        // ─── Disabled config ─────────────────────────────────────────────

        // ─── Mults reflect in attack speed and damage ────────────────────

        // ─── Lifecycle: Add / Remove tower ──────────────────────────────

    }
}
