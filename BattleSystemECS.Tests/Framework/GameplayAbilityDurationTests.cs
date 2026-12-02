using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayAbilityDurationTests
    {
        [Fact]
        public void TimedAbilityExpiresOnRemainingTime()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 1f, 1f, 1f, 1);
            int owner = store.AddEnemy(0, 0, 1f, 10f, 10f, 1f, 1, 1);
            Assert.True(store.TryAddAbility(owner, new GameplayAbilityDef("channel", "", 0f, 0f, -1, 0f,
                AbilityActivation.Instant, 0, 0)));
            Assert.True(store.TryBeginTimedAbility(owner, 0, 1f, ClockId.Enemy));
            Assert.Equal(AbilityPhase.Executing, store.GetAbility(owner, 0).State.Phase);
            store.GameplayEffectsRuntime.Tick(0.4f, ClockId.Enemy);
            Assert.Equal(AbilityPhase.Executing, store.GetAbility(owner, 0).State.Phase);
            store.GameplayEffectsRuntime.Tick(1f, ClockId.Combat);
            Assert.Equal(AbilityPhase.Executing, store.GetAbility(owner, 0).State.Phase);
            store.GameplayEffectsRuntime.Tick(0.6f, ClockId.Enemy);
            Assert.Equal(AbilityPhase.Expired, store.GetAbility(owner, 0).State.Phase);
        }

    }
}
