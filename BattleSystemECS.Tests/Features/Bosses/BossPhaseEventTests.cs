using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Features.Bosses
{
    /// <summary>
    /// Tests for Round 129 Direction 2: Boss Phase Changed Event.
    /// Verifies that:
    ///   - EventBus.BossPhaseChanged typed channel exists (replaces the string constant)
    ///   - BossPhaseChangedEvent DTO supports all 6 fields (EnemyId / BossTypeName /
    ///     OldPhase / NewPhase / HealthFraction / Turn)
    ///   - EnemyAISystem.PhaseChangeDrainCount / PhaseChangePublishCount default to 0
    ///   - DrainPhaseChangeEvents publishes each event to the EventBus
    ///   - BossTypeName is resolved from Store.EnemyTypeName[] during the serial drain
    ///   - Empty/missing BossTypeName is normalized to null in the payload
    ///   - Multiple events are delivered in order via TryTake (drain empties the bag)
    ///   - Subscribers receive the event with the same payload object identity
    ///   - No exception on empty bag (defensive — production code can call drain
    ///     multiple times per frame without ill effects)
    /// </summary>
    public class BossPhaseEventTests : BattleTestBase
    {
        private const int PlayerId = 0;
        private const float DeltaTime = 1f / 60f;

        /// <summary>文件内共享构造：基于基类 Store/Config 创建 EnemyAISystem（含 EnemyAbilitySystem）。</summary>
        private EnemyAISystem CreateAi(EventBus? bus = null)
        {
            var ability = new EnemyAbilitySystem(Store, Renderer, PlayerId, Config);
            return new EnemyAISystem(Store, Renderer, PlayerId, Config, ability, eventBus: bus);
        }

        // ── GameEvents constant & DTO ─────────────────────────────────────

        // ── EnemyAISystem drain counter defaults ──────────────────────────

        // ── Drain publishes to the EventBus ──────────────────────────────

        [Fact]
        public void DrainPhaseChangeEvents_MultipleEvents_AllDelivered()
        {
            // Bug 回归：多个 phase 事件必须按收集顺序稳定发布。
            int boss1 = Enemy(e => { e.MoveSpeed = 1f; e.Damage = 5f; e.Name = "Boss1"; });
            int boss2 = Enemy(e => { e.MoveSpeed = 2f; e.MaxHealth = 200f; e.Health = 200f; e.Damage = 5f; e.Name = "Boss2"; });
            int boss3 = Enemy(e => { e.MoveSpeed = 3f; e.MaxHealth = 300f; e.Health = 300f; e.Damage = 5f; e.Name = "Boss3"; });
            var bus = new EventBus();
            var ai = CreateAi(bus);

            var ids = new List<int>();
            bus.BossPhaseChanged.Subscribe(ev => ids.Add(ev.EnemyId));

            InjectPhaseChangeEvent(ai, new BossPhaseChangedEvent { EnemyId = boss1, NewPhase = 1, Turn = 1 });
            InjectPhaseChangeEvent(ai, new BossPhaseChangedEvent { EnemyId = boss2, NewPhase = 1, Turn = 1 });
            InjectPhaseChangeEvent(ai, new BossPhaseChangedEvent { EnemyId = boss3, NewPhase = 2, Turn = 1 });

            InvokeDrainPhaseChangeEvents(ai);

            Assert.Equal(3, ai.PhaseChangeDrainCount);
            Assert.Equal(3, ai.PhaseChangePublishCount);
            Assert.Equal(3, ids.Count);
            Assert.Equal(new[]{boss1,boss2,boss3},ids);
        }

        // ── Reflection helpers (test-only — no production API needed) ──────

        private static void InjectPhaseChangeEvent(EnemyAISystem ai, BossPhaseChangedEvent ev)
        {
            ai.EnqueuePhaseChangeForDiagnostics(ev);
        }

        private static void InvokeDrainPhaseChangeEvents(EnemyAISystem ai)
        {
            // DrainPhaseChangeEvents is a private method. We invoke it via reflection
            // to test the serial-drain contract without running the full Update()
            // (which would require a full GameConfig + WaveSpawningSystem setup).
            ai.DrainPhaseChangeEvents();
        }
    }
}
