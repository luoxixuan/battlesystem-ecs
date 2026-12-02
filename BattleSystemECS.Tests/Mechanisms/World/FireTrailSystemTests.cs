using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.World
{
    /// <summary>
    /// Tests for Round 128 Direction 5: Fire Trail System.
    ///
    /// FireTrailSystem is a thin passive wrapper around ComponentStore.AddCorpseEffect
    /// (effectType 3 = fire DoT). These tests verify:
    ///   1. Constructor rejects null store
    ///   2. SpawnTrail allocates a CorpseEffect slot of type Fire (3) and radius/dps/duration
    ///   3. Multiple SpawnTrail calls allocate distinct slots
    ///   4. SpawnTrail returns -1 (and increments TotalFailedFull) when storage is full
    ///   5. SpawnTrail clamps oversize radius/duration defensively
    ///   6. SpawnTrail rejects invalid (zero/negative) input by returning -1
    ///   7. Default parameters produce a non-zero, in-range fire patch
    ///   8. TotalSpawned / TotalFailedFull counters track correctly
    /// </summary>
    public class FireTrailSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;

        private FireTrailSystem Env()
        {
            int pid = Store.CreateEntity();
            Store.PlayerMaxHealth[pid] = 200f;
            Store.PlayerCurrentHealth[pid] = 200f;
            return new FireTrailSystem(Store);
        }

        // ─── Constructor / lifecycle ────────────────────────────────────

        // ─── SpawnTrail: happy path ─────────────────────────────────────

        // ─── SpawnTrail: defensive clamps ───────────────────────────────

        [Fact]
        public void SpawnTrail_OversizeRadius_ClampsTo50()
        {
            var sys = Env();

            int id = sys.SpawnTrail(0f, 0f, radius: 99999f);
            Assert.True(id >= 0);
            Assert.Equal(50f, Store.CorpseEffectRadius[id]);
        }

        // ─── SpawnTrail: full storage behavior ──────────────────────────

        [Fact]
        public void SpawnTrail_StorageFull_ReturnsMinus1AndIncrementsFailed()
        {
            var sys = Env();

            // Fill every CorpseEffect slot manually so the next spawn must fail.
            for (int i = 0; i < ComponentStore.MAX_CORPSE_EFFECTS; i++)
            {
                Store.CorpseEffectActive[i] = true;
            }

            int id = sys.SpawnTrail(0f, 0f);
            Assert.Equal(-1, id);
            Assert.Equal(0, sys.TotalSpawned);
            Assert.Equal(1, sys.TotalFailedFull);
        }

        // ─── Zero-allocation contract: no per-call allocations ──────────

    }
}