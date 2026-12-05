using System.Collections.Generic;
using BattleSystemECS.Core;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class Phase1HotPathTests
    {
        private static int Spawn(ComponentStore store) =>
            store.AddEnemyWithType(0, 0, 1, 10, 10, 1, 1, 1, "Normal");

        [Fact]
        public void SpawnKeepsOtherEnemiesTrapCooldowns()
        {
            using var store = new ComponentStore();
            int live = Spawn(store);
            int dying = Spawn(store);
            store.EnemyTrapCooldownTick = new Dictionary<int, int[]>();
            store.EnemyTrapCooldownTick[live] = new[]{91};
            store.EnemyTrapCooldownTick[dying] = new[]{92};
            store.DestroyEntity(dying);
            Assert.Equal(dying, Spawn(store));
            Assert.Equal(91, Assert.Single(store.EnemyTrapCooldownTick[live]));
            Assert.False(store.EnemyTrapCooldownTick.ContainsKey(dying));
        }

        [Fact]
        public void SparsePathLookupKeepsLowestEntityIdPrecedence()
        {
            using var store = new ComponentStore();
            int low = store.CreateEntity(), high = store.CreateEntity();
            store.ActivatePathModifier(high, 1, 1, 2, 5, 0);
            store.ActivatePathModifier(low, 1, 1, 2, 4, 0);
            Assert.True(store.IsWithinAnyPathModifier(2, 1));
            Assert.Equal(low, store.GetPathModifierIdAt(2, 1));
            Assert.Equal(4, store.GetPathModifierTargetPathId(2, 1));
            store.DeactivatePathModifier(low);
            Assert.Equal(high, store.GetPathModifierIdAt(2, 1));
            store.DestroyEntity(high);
            Assert.False(store.IsWithinAnyPathModifier(2, 1));
        }

        [Fact]
        public void TrackedCycleClearsOnRecycleAndFallsBackOnEscapedStorage()
        {
            using var store = new ComponentStore();
            int id = Spawn(store);
            Assert.False(store.MayHaveInvulnerabilityEnemies);
            Assert.False(store.MayHavePhaserEnemies);
            Assert.False(store.MayHaveBlinkerEnemies);
            Assert.False(store.MayHaveLeaperEnemies);
            store.SetEnemyInvulnerabilityFrames(id, 3);
            store.SetEnemyInvulnerabilityFrames(id, 5);
            store.SetEnemyPhaser(id, 1, 1);
            store.SetEnemyBlinker(id, 1, 1);
            store.SetEnemyLeaperArchetype(id, 2);
            Assert.True(store.MayHaveInvulnerabilityEnemies);
            Assert.True(store.MayHavePhaserEnemies);
            Assert.True(store.MayHaveBlinkerEnemies);
            Assert.True(store.MayHaveLeaperEnemies);
            store.DestroyEntity(id);
            Assert.False(store.MayHaveInvulnerabilityEnemies);
            Assert.False(store.MayHavePhaserEnemies);
            Assert.False(store.MayHaveBlinkerEnemies);
            Assert.False(store.MayHaveLeaperEnemies);
            id = Spawn(store);
            store.EnemyInvulnFramesLeft[id] = 3;
            store.EnemyIsPhaser[id] = true;
            store.EnemyIsBlinker[id] = true;
            store.EnemyLeaperArchetype[id] = 1;
            Assert.True(store.MayHaveInvulnerabilityEnemies);
            Assert.True(store.MayHavePhaserEnemies);
            Assert.True(store.MayHaveBlinkerEnemies);
            Assert.True(store.MayHaveLeaperEnemies);
        }

        [Fact]
        public void TypedSpawnPreservesModeledTypeAndDefersStableDisplayName()
        {
            using var store = new ComponentStore();
            const string type = "LifeLinker";
            int elite = store.AddEnemyWithType(0, 0, 1, 10, 10, 1, 1, 1, type, true);
            store.SetWaveEnemyName(elite, "[ELITE] ", type, 1, 2, 3, 4);
            int version = store.GetEntityNameVersion(elite);
            Assert.Equal(type, store.EnemyTypeName[elite]);
            Assert.True(store.EnemyIsElite[elite]);
            Assert.Equal("[ELITE] LifeLinkerL1W2T3E4", store.GetName(elite));
            Assert.Equal(version, store.GetEntityNameVersion(elite));
            store.SetEntityName(elite, "override");
            Assert.Equal("override", store.GetName(elite));
            store.DestroyEntity(elite);
            Assert.Equal(elite, Spawn(store));
            Assert.Equal($"Entity_{elite}", store.GetName(elite));

            int legacy = store.AddEnemy(0, 0, 1, 10, 10, 1, 1, 1, "[ELITE] NormalL1W2");
            Assert.Equal("Normal", store.EnemyTypeName[legacy]);
            Assert.True(store.EnemyIsElite[legacy]);
        }
    }
}
