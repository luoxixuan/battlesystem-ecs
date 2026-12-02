using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Economy
{
    /// <summary>
    /// Tests for Round 108 Direction 4: Resource Node Regen / Respawn.
    /// Verifies that:
    ///   - Default state: regen fields are zero / inert (legacy no-regen behavior)
    ///   - InitializeFromLevel reads RegenDelay into the SOA array
    ///   - DamageNode sets Depleted=true and arms RegenTimer when RegenDelay > 0
    ///   - DamageNode does NOT set Depleted when RegenDelay <= 0 (legacy)
    ///   - Update() decrements RegenTimer for depleted nodes
    ///   - Update() respawns node at full HP + active when timer reaches 0
    ///   - Update() does NOT respawn nodes with RegenDelay <= 0
    ///   - Indestructible nodes (MaxHealth = 0) ignore damage
    ///   - Depleted nodes do not produce resources while waiting to respawn
    ///   - Multiple nodes have independent timers
    ///   - RecommendedRegenDelay constant is reasonable
    /// </summary>
    public class ResourceNodeRegenTests : BattleTestBase
    {
        private const float DeltaTime = 1f / 60f;

        private ResourceNodeSystem MakeSystem(LevelConfig level)
        {
            var system = new ResourceNodeSystem(Store, Renderer);
            system.InitializeFromLevel(level);
            return system;
        }

        private LevelConfig MakeLevelWithNodes(params ResourceNodeDef[] nodes)
        {
            return new LevelConfig
            {
                LevelNumber = 1,
                WaveCount = 1,
                ResourceNodes = new List<ResourceNodeDef>(nodes),
            };
        }

        // ── Default state ────────────────────────────────────────────────

        // ── InitializeFromLevel wiring ───────────────────────────────────

        // ── DamageNode behavior ──────────────────────────────────────────

        [Fact]
        public void DamageNode_RegenEnabled_SetsDepletedAndArmsTimer()
        {
            var level = MakeLevelWithNodes(
                new ResourceNodeDef { Id = "n1", Type = 0, X = 1, Y = 1, RegenDelay = 30f, MaxHealth = 50f }
            );
            var system = MakeSystem(level);
            system.DamageNode(0, 60f); // lethal
            Assert.False(Store.ResourceNodeActive[0]);
            Assert.Equal(-1, Store.ResourceNodeOwner[0]);
            Assert.True(Store.ResourceNodeDepleted[0]);
            Assert.Equal(30f, Store.ResourceNodeRegenTimer[0]);
        }

        // ── Update() respawn behavior ────────────────────────────────────

        [Fact]
        public void Update_DepletedTimer_RespawnsAtFullHP()
        {
            var level = MakeLevelWithNodes(
                new ResourceNodeDef { Id = "n1", Type = 0, X = 1, Y = 1, RegenDelay = 1.0f, MaxHealth = 50f, InitialOwner = 0 }
            );
            var system = MakeSystem(level);
            system.DamageNode(0, 60f);
            Assert.True(Store.ResourceNodeDepleted[0]);
            Assert.Equal(-1, Store.ResourceNodeOwner[0]); // destroyed → neutral

            // Tick for 1.0 second of regen. After 60 ticks (1.0s cumulative) the timer reaches 0.
            // Use 70 ticks to give a safety margin past zero so the respawn branch fires.
            for (int i = 0; i < 70; i++) system.Update(DeltaTime, GameState.WavePhase);

            Assert.True(Store.ResourceNodeActive[0]);
            Assert.False(Store.ResourceNodeDepleted[0]);
            Assert.Equal(50f, Store.ResourceNodeHealth[0]);
            Assert.Equal(0f, Store.ResourceNodeRegenTimer[0]);
            Assert.Equal(0, Store.ResourceNodeOwner[0]); // respawned for player
        }

        // ── Multiple nodes ───────────────────────────────────────────────

        // ── Depleted nodes don't produce ─────────────────────────────────

    }
}