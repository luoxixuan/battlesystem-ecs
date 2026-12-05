using System;
using System.Collections.Generic;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class SourceDeathCleanupMetadataTests
    {
        [Fact]
        public void CleanupPreservesRuntimeTargetOrderAndReverseSlotsAfterSwapRemoval()
        {
            using var store = new ComponentStore();
            int source = Spawn(store), otherSource = Spawn(store);
            int third = Spawn(store), second = Spawn(store), first = Spawn(store);

            var firstLow = Apply(store, source, first, 201, SourceDeathPolicy.Remove);
            var persistent = Apply(store, source, first, 202, SourceDeathPolicy.Persist);
            var firstHigh = Apply(store, source, first, 203, SourceDeathPolicy.Remove);
            var secondOnly = Apply(store, source, second, 204, SourceDeathPolicy.Remove);
            var thirdOnly = Apply(store, source, third, 205, SourceDeathPolicy.Remove);
            var other = Apply(store, otherSource, first, 206, SourceDeathPolicy.Remove);
            var transfer = Apply(store, source, first, 207, SourceDeathPolicy.Transfer);
            var events = store.GameplayEffectsRuntime.Events;
            int before = events.Count;

            store.GameplayEffectsRuntime.CleanupEntity(source);

            var removed = new List<EffectHandle>();
            for (int i = before; i < events.Count; i++)
            {
                var record = events.Get(i);
                Assert.Equal(GameplayEventType.EffectRemoved, record.Type);
                removed.Add(record.Effect);
            }
            Assert.Equal(new[] { firstHigh, firstLow, secondOnly, thirdOnly }, removed);
            Assert.Equal(3, store.GetEffectCount(first));
            Assert.Equal(0, store.GetEffectCount(second));
            Assert.Equal(0, store.GetEffectCount(third));
            var firstTarget = store.GetEntityHandle(first);
            Assert.True(store.TryGetActiveEffect(firstTarget, persistent, out _, out _, out _));
            Assert.True(store.TryGetActiveEffect(firstTarget, other, out _, out _, out _));
            Assert.True(store.TryGetActiveEffect(firstTarget, transfer, out _, out _, out _));
        }

        [Fact]
        public void MetadataRejectsStaleSlotAndTargetGenerationsWithoutChangingPoolDiagnostics()
        {
            using var store = new ComponentStore();
            int source = Spawn(store), targetId = Spawn(store);
            var target = store.GetEntityHandle(targetId);
            var oldHandle = Apply(store, source, targetId, 210, SourceDeathPolicy.Remove);
            // Deliberately leave a stale slot to exercise the read-only resolver's skip path.
            Assert.True(store.GameplayEffects.Release(oldHandle));
            var current = Apply(store, source, targetId, 211, SourceDeathPolicy.Remove);
            Assert.Equal(oldHandle.Index, current.Index);
            Assert.NotEqual(oldHandle.Generation, current.Generation);
            var pool = store.GameplayEffects.Handles;
            var before = (pool.StaleResolveCount, pool.InactiveResolveCount, pool.InvalidResolveCount, pool.LastFailure);

            Assert.False(store.TryGetSourceDeathRemovalAt(targetId, 0, source, out _, out var stale));
            Assert.False(stale.IsValid);
            Assert.False(store.TryGetSourceDeathRemovalAt(targetId, -1, source, out _, out _));
            Assert.False(store.TryGetSourceDeathRemovalAt(targetId, 2, source, out _, out _));
            Assert.False(store.GameplayEffects.TryGetSourceDeathRemoval(current, source,
                new EntityHandle(target.Index, target.Generation + 1), out _));
            Assert.True(store.TryGetSourceDeathRemovalAt(targetId, 1, source, out var actualTarget, out var matching));
            Assert.Equal(target, actualTarget);
            Assert.Equal(current, matching);
            Assert.Equal(before, (pool.StaleResolveCount, pool.InactiveResolveCount, pool.InvalidResolveCount, pool.LastFailure));
        }

        private static int Spawn(ComponentStore store) => store.AddEnemy(0, 0, 1f, 20f, 20f, 1f, 1, 1);

        private static EffectHandle Apply(ComponentStore store, int source, int target, int id, SourceDeathPolicy policy)
        {
            var definition = new GameplayEffectDefinition(new EffectId(id), EffectType.Duration,
                Array.Empty<ModifierDefinition>(), 30f, 0f, ClockId.Combat, StackingBehavior.None,
                1, RefreshPolicy.None, policy, EffectPayloadKind.GameplayEvent, default, Array.Empty<ExecutionId>());
            Assert.True(store.GameplayEffectsRuntime.TryApply(definition.Id, definition,
                store.GetEntityHandle(source), store.GetEntityHandle(target), out var handle));
            return handle;
        }
    }
}
