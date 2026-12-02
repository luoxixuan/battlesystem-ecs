using System;
using System.Collections.Generic;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayRuntimeTests
    {
        // 只订阅指定类型、阈值永不越过的观察定义：事件计入触发器帧预算但不产生效果
        private static TriggerDefinition[] Observe(params GameplayEventType[] types)
        {
            var definitions = new TriggerDefinition[types.Length];
            for (int i = 0; i < types.Length; i++)
                definitions[i] = new TriggerDefinition(new TriggerId(i), types[i], new EffectId(0), new ConsumerId(0), threshold: int.MaxValue);
            return definitions;
        }

        [Fact]
        public void PeriodicRuntimeSubmitsNonZeroDamageWithOwnerAndProvenance()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 10f, 1f, 1f, 1);
            store.PlayerMaxMana[0] = 100f;
            int sourceId = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            int targetId = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            var definition = new GameplayEffectDefinition(new EffectId(41), EffectType.Periodic, Array.Empty<ModifierDefinition>(), 3f, 1f, ClockId.Combat, StackingBehavior.None, 1, RefreshPolicy.None, SourceDeathPolicy.Persist, EffectPayloadKind.Damage, default(TagId), Array.Empty<ExecutionId>(), periodicMagnitude: 2f);
            var source = store.GetEntityHandle(sourceId);
            var target = store.GetEntityHandle(targetId);
            Assert.True(store.GameplayEffectsRuntime.TryApply(definition.Id, definition, source, target, out _, ownerPlayerId: 0, provenanceId: 77));

            store.GameplayEffectsRuntime.Tick(1f, ClockId.Combat);

            Assert.True(store.EnemyHealth[targetId] < 10f);
            Assert.Contains(GameplayEventType.EffectApplied, Events(store.GameplayEffectsRuntime.Events));
            Assert.Contains(GameplayEventType.HitConfirmed, Events(store.DamageResolver.Events));
            var hit = store.DamageResolver.Events.Get(0);
            Assert.Equal(41, hit.EffectDefinition.Value);
            Assert.Equal(77L, hit.ProvenanceId);
        }

        [Fact]
        public void TriggerOverflowPublishesAbortAndNextFrameRecovers()
        {
            var store = new ComponentStore(); var source = store.GetEntityHandle(store.AddEnemy(0f, 0f, 1f, 10f, 10f, 1f, 1, 1)); var target = store.GetEntityHandle(store.AddEnemy(1f, 0f, 1f, 10f, 10f, 1f, 1, 1)); var runtime = new GameplayTriggerRuntime(store, store.GameplayEffectsRuntime, 1, 1); var q = new GameplayEventQueue(2); Assert.True(q.TryPublish(new GameplayEvent(GameplayEventType.HitConfirmed, source, target, 1))); Assert.True(q.TryPublish(new GameplayEvent(GameplayEventType.HitConfirmed, source, target, 2))); runtime.Consume(q, Observe(GameplayEventType.HitConfirmed)); Assert.True(runtime.LoopAborts > 0); int aborts = runtime.LoopAborts; runtime.ResetFrame(); var recovered = new GameplayEventQueue(1); Assert.True(recovered.TryPublish(new GameplayEvent(GameplayEventType.HitConfirmed, source, target, 3))); Assert.Equal(0, runtime.Consume(recovered, Observe(GameplayEventType.HitConfirmed), clear: true)); Assert.Equal(aborts, runtime.LoopAborts); Assert.Equal(0, runtime.NextEvents.Count);
        }

        [Fact]
        public void LegacyPeriodicIsNotDoubleTicked()
        {
            var store = new ComponentStore(); store.AddPlayer(0, 10f, 1f, 1f, 1); int enemy = store.AddEnemy(0, 0, 1f, 20f, 20f, 1f, 1, 1); var legacy = new BuffSystem(store, 0); legacy.ApplyDot(enemy, 1f, 2); var typed = new GameplayEffectDefinition(new EffectId(83), EffectType.Periodic, Array.Empty<ModifierDefinition>(), 2f, 1f, ClockId.Combat, StackingBehavior.None, 1, RefreshPolicy.None, SourceDeathPolicy.Persist, EffectPayloadKind.Damage, default(TagId), Array.Empty<ExecutionId>(), periodicMagnitude: 1f); Assert.True(store.GameplayEffectsRuntime.TryApply(typed.Id, typed, store.GetEntityHandle(0), store.GetEntityHandle(enemy), out _, ownerPlayerId: 0)); var scheduler = new FrameScheduler(store, new Config.GameConfig()); scheduler.SkillBuff.Buff = legacy; scheduler.SealGraphComposition(); scheduler.Tick(1f, 0); Assert.Equal(18f, store.EnemyHealth[enemy], 3);
        }

        [Fact]
        public void BuildPhaseRejectsRealTimeEnemyDamageWithoutLeavingDeathQueue()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 10f, 1f, 1f, 1);
            int enemy = store.AddEnemy(0f, 0f, 1f, 10f, 10f, 1f, 1, 1);
            var spec = new PeriodicSpec(1f, new ExecutionId(100), EffectPayloadKind.Damage, MagnitudeSource.Constant, FirstTickPolicy.NextInterval, CatchUpPolicy.CatchUpAll, magnitude: 3f);
            var def = new GameplayEffectDefinition(new EffectId(100), EffectType.Periodic, Array.Empty<ModifierDefinition>(), 2f, ClockId.RealTime, StackingBehavior.None, 1, RefreshPolicy.None, SourceDeathPolicy.Persist, EffectPayloadKind.Damage, default(TagId), spec, Array.Empty<ExecutionId>());
            Assert.True(store.GameplayEffectsRuntime.TryApply(def.Id, def, store.GetEntityHandle(0), store.GetEntityHandle(enemy), out _, ownerPlayerId: 0));
            var scheduler = new FrameScheduler(store, new Config.GameConfig()) { Phase = GameState.BuildPhase };
            scheduler.SkillBuff.Buff = null;
            scheduler.SealGraphComposition();
            scheduler.Tick(1f, 0);
            Assert.Equal(10f, store.EnemyHealth[enemy], 3);
            Assert.Equal(0, store.DamageResolver.PendingRequestCount);
            Assert.Equal(0, store.DeathEnqueueCount);
            scheduler.Tick(1f, 1);
            Assert.Equal(10f, store.EnemyHealth[enemy], 3);
        }

        private static (int StackCount, float Computed, float TickDamage) MeasureStackedPeriodic(
            bool viaRestack, float periodic, float add)
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 10f, 1f, 1f, 1);
            int target = store.AddEnemy(0, 0, 1f, 100f, 100f, 1f, 1, 1);
            var key = CatalogRegistries.DamageOutputMultiplier;
            var definition = StackingPeriodic(viaRestack ? 947 : 946, periodic, add, SnapshotPolicy.ReevaluateOnRead);
            store.AttributeAggregator.SetBase(target, key, 1f);
            if (viaRestack)
            {
                Assert.True(store.GameplayEffectsRuntime.TryAdopt(
                    PeriodicApp(definition, store, 0, target, "BurnA"), 0, out _));
                Assert.True(store.GameplayEffectsRuntime.TryRestack(
                    PeriodicApp(definition, store, 0, target, "BurnA"), 0, out _));
            }
            else
            {
                Assert.True(store.GameplayEffectsRuntime.TryApply(definition.Id, definition,
                    store.GetEntityHandle(0), store.GetEntityHandle(target), out _, ownerPlayerId: 0));
                Assert.True(store.GameplayEffectsRuntime.TryApply(definition.Id, definition,
                    store.GetEntityHandle(0), store.GetEntityHandle(target), out _, ownerPlayerId: 0));
            }
            Assert.True(store.TryGetActiveEffectAt(target, 0, out var active, out _, out _));
            float computed = store.AttributeAggregator.GetComputed(target, key, 1f);
            float before = store.EnemyHealth[target];
            store.GameplayEffectsRuntime.Tick(1f, ClockId.Combat);
            return (active.StackCount, computed, before - store.EnemyHealth[target]);
        }

        private static GameplayEffectDefinition StackingPeriodic(int id, float periodic, float add,
            SnapshotPolicy snapshot)
        {
            return new GameplayEffectDefinition(new EffectId(id), EffectType.Periodic,
                new[] { new ModifierDefinition(CatalogRegistries.DamageOutputMultiplier, AttributeModifierOp.Add, add,
                    snapshot: snapshot) },
                8f, 1f, ClockId.Combat, StackingBehavior.MaxStacks, 4, RefreshPolicy.None,
                SourceDeathPolicy.Persist, EffectPayloadKind.Damage, default(TagId),
                Array.Empty<ExecutionId>(), stackKey: new TagId(id), periodicMagnitude: periodic);
        }

        private static HashSet<GameplayEventType> Events(GameplayEventQueue queue)
        {
            var result = new HashSet<GameplayEventType>(); for (int i = 0; i < queue.Count; i++) result.Add(queue.Get(i).Type); return result;
        }

        private static int LastRejectReason(ComponentStore store)
        {
            var queue = store.GameplayEffectsRuntime.Events;
            for (int i = queue.Count - 1; i >= 0; i--)
                if (queue.Get(i).Type == GameplayEventType.EffectRejected) return queue.Get(i).Reason;
            return -1;
        }

        private static GameplayEffectApplication PeriodicApp(GameplayEffectDefinition definition, ComponentStore store,
            int sourceId, int targetId, string name = "")
        {
            var runtime = new ActiveGameplayEffect(default(EffectHandle), definition.Id,
                store.GetEntityHandle(sourceId), store.GetEntityHandle(targetId), definition.Duration,
                2, definition.Periodic.HasValue ? definition.Periodic.Value.Magnitude : 0f, ClockId.Combat,
                FirstTickPolicy.NextInterval, CatchUpPolicy.CatchUpAll, SourceDeathPolicy.Persist);
            return new GameplayEffectApplication(definition,
                new LegacyEffectSnapshot(name, -1, AttributeModifierOp.Add, 1f), runtime);
        }
    }
}
