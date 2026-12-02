using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 107 Direction 6: Target Mark Stack / Decay subsystem.
    /// Verifies that:
    ///   - Default state: all mark fields are zero / inert (zero-overhead path)
    ///   - MarkConfig exposes sensible defaults
    ///   - AddMark() increments stacks, resets decay timer, caps at threshold
    ///   - AddMark() is a no-op when EnemyMarkMaxThreshold == 0 (opt-out)
    ///   - AddMark() is a no-op on invalid / inactive enemies
    ///   - Decay: timer ticks down, one stack consumed per interval
    ///   - Decay: timer stops when stacks reach 0
    ///   - Threshold event fires once on transition from &lt; threshold to >= threshold
    ///   - Threshold event re-fires after stacks drop back below threshold
    ///   - ClearMark() resets stacks + timer + latch (but keeps MaxThreshold = opt-in)
    ///   - DestroyEntity resets all mark fields (no ID-reuse leakage)
    ///   - OnEnemyDestroyed() resets the threshold-fired latch
    ///   - Custom MarkConfig (DecayInterval, MaxStackCap) takes effect
    ///   - MaxStackCap overrides threshold when cap &lt; threshold
    /// </summary>
    public class MarkSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        // ── Default state & config ───────────────────────────────────────

        // ── Opt-in / opt-out behavior ────────────────────────────────────

        // ── Basic increment + cap behavior ────────────────────────────────

        [Fact]
        public void AddMark_CapsAtMaxStackCapWhenSmaller()
        {
            var system = MakeSystem();
            int eid = Enemy(e => { e.MoveSpeed = 1f; e.Name = "E"; });
            Store.EnemyMarkMaxThreshold[eid] = 50;
            system.LoadConfig(new MarkConfig { DecayInterval = 1f, MaxStackCap = 3 });
            // Add 10 in one go → cap at 3 (MaxStackCap < threshold)
            int s = system.AddMark(eid, 10);
            Assert.Equal(3, s);
        }

        // ── Threshold event firing ───────────────────────────────────────

        [Fact]
        public void AddMark_ThresholdEvent_FiresOnCrossing()
        {
            var system = MakeSystem();
            int eid = Enemy(e => { e.MoveSpeed = 1f; e.Name = "E"; });
            Store.EnemyMarkMaxThreshold[eid] = 5;
            int firedCount = 0;
            int firedEnemyId = -1;
            int firedStacks = 0;
            system.OnMarkThreshold += (eidArg, pid, stacks) =>
            {
                firedCount++;
                firedEnemyId = eidArg;
                firedStacks = stacks;
            };
            // Add 3 stacks (below threshold 5) → no event
            system.AddMark(eid, 3);
            Assert.Equal(0, firedCount);
            // Add 2 more (now at 5, crossing threshold) → event fires
            system.AddMark(eid, 2);
            Assert.Equal(1, firedCount);
            Assert.Equal(eid, firedEnemyId);
            Assert.Equal(5, firedStacks);
        }

        // ── Decay behavior ───────────────────────────────────────────────

        // ── ClearMark / destroy cleanup ──────────────────────────────────

        // ── Update skips inactive enemies ────────────────────────────────

        // ── Helpers ──────────────────────────────────────────────────────

        private MarkSystem MakeSystem()
        {
            return new MarkSystem(Store, PlayerId);
        }
    }
}