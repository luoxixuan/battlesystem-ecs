using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Framework;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SteadyBattleAllocationCollection
{
    public const string Name = "Steady battle allocation";
}

[Collection(SteadyBattleAllocationCollection.Name)]
public sealed class SteadyBattleAllocationGuardTests
{
    [Fact]
    public void FiveHundredEnemySteadyBattleAllocatesZeroBytes()
    {
        const int player = 1, population = 500, warmup = 120, measuredTicks = 600;
        bool previousLog = ConsoleLogger.EnableLog;
        ConsoleLogger.EnableLog = false;
        try
        {
            // Same config loader, composition, spawn stream and tower layout as the
            // Android churn benchmark; only the allocation counter is .NET-specific.
            var logger = new ConsoleLogger();
            var config = GameConfigLoader.LoadConfig(logger);
            var ai = config.GetCachedBehaviorTree("Normal");
            Assert.NotNull(ai);

            using var world = new ComponentStore();
            world.Determinism.Reset(42);
            world.AddPlayer(player, 10f, 1f, 100f, 1, 20);
            world.PlayerMaxHealth[player] = world.PlayerCurrentHealth[player] = 1000000f;
            world.PlayerAttackDamage[player] = 100f;
            world.PlayerAttackRange[player] = 10f;
            world.PlayerAttackSpeed[player] = 1f;
            world.PositionX[player] = 5f;
            world.PositionY[player] = 0f;
            world.PositionActive[player] = true;
            world.SetPlayerGold(player, 9999);

            var runtime = BenchmarkCompositionFactory.Create(world, config, logger, player,
                scenarioKind: FrameScenarioKind.FixedPopulationBenchmark);
            Assert.NotEmpty(runtime.Scheduler.FrameGraphTopologyHash);
            Assert.True(runtime.StateMachine.CurrentState == GameState.BuildPhase ||
                runtime.StateMachine.TransitionTo(GameState.BuildPhase));
            var random = new Random(42);
            int spawned = 0;

            void Refill()
            {
                int missing = population - world.GetActiveEnemyCount();
                for (int j = 0; j < missing; j++)
                {
                    int x = random.Next(0, 10), y = random.Next(12, 19);
                    float speed = .20f + .06f * (spawned++ % 4);
                    int id = world.AddEnemyWithType(x, y, speed, 45f, 45f, 5f, 1, 1, "Normal");
                    world.SetEnemyAIAction(id, "");
                    world.EnemyBehaviorTree[id] = ai;
                }
            }

            Refill();
            PlaceTowerRow(world, TowerType.Sniper, 16, 25f, 5, .8f, 200f, 1, 3, 6, 8);
            PlaceTowerRow(world, TowerType.Tesla, 13, 18f, 3, 1.2f, 120f, 1, 3, 6, 8);
            PlaceTowerRow(world, TowerType.AOE, 10, 20f, 3, 1f, 150f, 1, 3, 6, 8);
            PlaceTowerRow(world, TowerType.Basic, 7, 15f, 3, 1f, 50f, 1, 3, 6, 8);
            PlaceTowerRow(world, TowerType.Basic, 4, 15f, 3, 1f, 50f, 2, 4, 5, 7);
            world.RebuildSpatialGrid();
            Assert.Equal(20, world.ActiveTowerIds.Count);
            Assert.True(runtime.StateMachine.TransitionTo(GameState.WavePhase));

            for (int tick = 1; tick <= warmup; tick++)
            {
                if (tick > 1) Refill();
                runtime.Scheduler.TickGameTurn(1f, tick);
            }

            int killsBefore = world.TotalKills;
            int peak = world.GetActiveEnemyCount();
            int gridOverflow = world.SpatialGrid.OverflowCount;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int tick = warmup + 1; tick <= warmup + measuredTicks; tick++)
            {
                Refill();
                runtime.Scheduler.TickGameTurn(1f, tick);
                peak = Math.Max(peak, world.GetActiveEnemyCount());
                gridOverflow = Math.Max(gridOverflow, world.SpatialGrid.OverflowCount);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // An empty pipeline, a short-circuited wave or dropped work must not pass.
            Assert.InRange(peak, 400, population);
            Assert.True(world.TotalKills - killsBefore >= 20000, "Expected sustained enemy churn in the measured window.");
            Assert.Equal(spawned, world.TotalKills + world.GetActiveEnemyCount());
            Assert.Equal(0, gridOverflow);
            Assert.Equal(0L, world.DamageResolver.GetRejectionCount(DamageRejectionReason.RequestQueueOverflow));
            Assert.Equal(0L, world.ResourceResolver.GetRejectionCount(ResourceRejectionReason.RequestQueueOverflow));
            Assert.Equal(0L, world.DamageResolver.EventOverflowCount);
            Assert.Equal(0L, world.ResourceResolver.EventOverflowCount);
            Assert.Equal(0L, world.GameplayTriggersRuntime.LoopAborts);
            Assert.Equal(0L, allocated);
        }
        finally
        {
            ConsoleLogger.EnableLog = previousLog;
        }
    }

    private static void PlaceTowerRow(ComponentStore world, TowerType type, int y,
        float damage, int range, float speed, float cost, params int[] columns)
    {
        foreach (int x in columns)
        {
            int id = world.CreateEntity();
            world.AddTower(id, type, damage, range, speed, 1, cost);
            world.PositionX[id] = x;
            world.PositionY[id] = y;
        }
    }
}
