using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayScheduleClockTests
    {
        [Fact]
        public void PeriodicDueUsesFloatAccumulator_Dt01Period03_TicksOnFrame3()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 1f, 1f, 1f, 1);
            int source = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            int target = store.AddEnemy(1, 0, 1f, 100f, 100f, 1f, 1, 1);
            var def = Periodic(50, ClockId.Combat, period: 0.3f, duration: 10f, magnitude: 1f);
            Assert.True(store.GameplayEffectsRuntime.TryApply(def.Id, def,
                store.GetEntityHandle(source), store.GetEntityHandle(target), out _, ownerPlayerId: 0));
            store.GameplayEffectsRuntime.Tick(0.1f, ClockId.Combat);
            store.GameplayEffectsRuntime.Tick(0.1f, ClockId.Combat);
            Assert.Equal(100f, store.EnemyHealth[target], 3);
            store.GameplayEffectsRuntime.Tick(0.1f, ClockId.Combat);
            Assert.Equal(99f, store.EnemyHealth[target], 3);
        }

        private static GameplayEffectDefinition Periodic(int id, ClockId clock, float period, float duration, float magnitude)
        {
            var spec = new PeriodicSpec(period, FirstTickPolicy.NextInterval, CatchUpPolicy.CatchUpAll,
                default(ExecutionId), DamageType.True, ElementType.None, magnitude);
            return new GameplayEffectDefinition(new EffectId(id), EffectType.Periodic,
                Array.Empty<ModifierDefinition>(), duration, clock, StackingBehavior.None, 1,
                RefreshPolicy.None, SourceDeathPolicy.Persist, EffectPayloadKind.Damage, default(TagId),
                spec, Array.Empty<ExecutionId>());
        }
    }
}
