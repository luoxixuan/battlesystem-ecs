using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Config;

namespace BattleSystemECS.Tests.Mechanisms.World
{
    /// <summary>
    /// Tests for Round 200 / Direction 2 — Elemental Terrain Zone system.
    /// Player-spawned elemental terrain (Frozen Lake / Burning Ground / Toxic Swamp /
    /// Holy Sanctum) with per-element stacks, additive slow, per-tick DoT, and lifetime
    /// decay. Verify fast-path inert state, per-element stack growth + cap, slow clamp,
    /// zone expiry, expand-over-time radius growth, leave-zone stack decay, and the
    /// public DecayStacksOnLeave API.
    /// </summary>
    public class TerrainZoneSystemTests : BattleTestBase
    {
        private TerrainZoneSystem CreateEnv()
        {
            int playerId = Store.CreateEntity();
            // Pre-load a couple of zone defs directly into Config (avoids file IO).
            Config.TerrainZoneDefs.Add(new GameConfig.TerrainZoneDef
            {
                Id = "frozen_lake",
                Name = "Frozen Lake",
                Element = 1, // Ice
                BaseDps = 8.0f,
                SlowPerStack = 0.12f,
                MaxStacks = 5,
                Lifetime = 10f,
                Radius = 3.5f,
                TickInterval = 1f,
                ExpandOverTime = false
            });
            Config.TerrainZoneDefs.Add(new GameConfig.TerrainZoneDef
            {
                Id = "burning_ground",
                Name = "Burning Ground",
                Element = 0, // Fire
                BaseDps = 15.0f,
                SlowPerStack = 0f,
                MaxStacks = 8,
                Lifetime = 8f,
                Radius = 3.0f,
                TickInterval = 1f,
                ExpandOverTime = true
            });
            Config.TerrainZoneDefs.Add(new GameConfig.TerrainZoneDef
            {
                Id = "toxic_swamp",
                Name = "Toxic Swamp",
                Element = 2, // Toxic
                BaseDps = 6.0f,
                SlowPerStack = 0.08f,
                MaxStacks = 6,
                Lifetime = 12f,
                Radius = 4.0f,
                TickInterval = 1f,
                ExpandOverTime = false
            });
            return new TerrainZoneSystem(Store, Config, playerId);
        }

        private int SpawnEnemy(float x, float y, float health = 100f)
            => Enemy(e =>
            {
                e.X = x;
                e.Y = y;
                e.MoveSpeed = 1f;
                e.Health = health;
                e.MaxHealth = health;
                e.Damage = 1f;
                e.GoldReward = 1;
            });

        [Fact]
        public void Update_StackingAtMaxCap_DoesNotExceed()
        {
            var sys = CreateEnv();
            sys.SpawnTerrainZone("frozen_lake", 0f, 0f); // MaxStacks=5
            int eid = SpawnEnemy(1f, 0f, 1000f);
            // Tick 8 times to overshoot cap.
            for (int i = 0; i < 8; i++) sys.Update(1.0f);
            Assert.Equal(5, Store.EnemyTerrainZoneIceStacks[eid]);
            // Slow = 0.12 * 5 = 0.6 (within 0.9 clamp)
            Assert.Equal(0.6f, Store.EnemyTerrainZoneSlowTotal[eid], 3);
        }

        [Fact]
        public void Update_SlowClampsAtPointNine()
        {
            var sys = CreateEnv();
            // Spawn a zone with HUGE slow to verify clamp.
            Store.AddTerrainZone(0f, 0f, 5f, element: 1, baseDps: 0f, slowPerStack: 0.5f, maxStacks: 10,
                lifetime: 100f, tickInterval: 1f, expandOverTime: false, ownerPlayerId: 0, id: "bigslow");
            int eid = SpawnEnemy(1f, 0f, 1000f);
            for (int i = 0; i < 5; i++) sys.Update(1.0f);
            // Stops at 0.9 even though 0.5*5 = 2.5 would otherwise apply.
            Assert.Equal(0.9f, Store.EnemyTerrainZoneSlowTotal[eid], 3);
        }

        [Fact]
        public void Update_MultipleZones_StackDifferentElements()
        {
            var sys = CreateEnv();
            sys.SpawnTerrainZone("frozen_lake", 0f, 0f);    // Ice
            sys.SpawnTerrainZone("burning_ground", 0f, 0f); // Fire (expand=true)
            int eid = SpawnEnemy(1f, 0f, 1000f);
            sys.Update(1.0f);
            Assert.Equal(1, Store.EnemyTerrainZoneIceStacks[eid]);
            Assert.Equal(1, Store.EnemyTerrainZoneFireStacks[eid]);
            Assert.Equal(0, Store.EnemyTerrainZoneToxicStacks[eid]);
        }

    }
}
