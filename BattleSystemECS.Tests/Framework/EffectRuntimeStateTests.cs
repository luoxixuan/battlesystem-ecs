using BattleSystemECS.Core.GAS;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class EffectRuntimeStateTests
    {
        [Fact]
        public void SourceDeathRemovePolicyExpiresBeforeTick()
        {
            var store = new ComponentStore();
            int source = store.AddEnemy(0, 0, 1, 10, 10, 1, 1, 1);
            int target = store.AddEnemy(0, 0, 1, 10, 10, 1, 1, 1);
            var effect = LegacyEffectAdapter.ToRuntime(GameplayEffectDef.Periodic("source", -1, 1f, 2f, 1f), source, target);
            effect.SourceDeath = SourceDeathPolicy.Remove;
            Assert.True(store.TryAddEffect(target, effect));
            store.DestroyEntity(source);

            new BuffSystem(store, 0).Update(1f);

            Assert.Equal(0, store.GetEffectCount(target));
        }

        [Fact]
        public void MaxStacksRestackIncrementsWithoutRefreshingTimer()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 1f, 1f, 1f, 1);
            int target = store.AddEnemy(0, 0, 1, 20, 20, 1, 1, 1);
            var definition = GameplayEffectDef.Periodic("stack-only", -1, 1f, 4f, 1f,
                StackingBehavior.MaxStacks, 3);
            var system = new BuffSystem(store, 0);
            system.ApplyDot(target, definition);
            store.GameplayEffectsRuntime.Tick(0.5f, ClockId.Combat);
            system.ApplyDot(target, definition);

            Assert.True(store.TryGetActiveEffectAt(target, 0, out var active, out _, out _));
            Assert.True(active.RuntimeOwned);
            Assert.Equal(2, active.StackCount);
            Assert.Equal(3.5f, active.RemainingTime, 3);
        }

        [Fact]
        public void ApplyDot_IsRuntimeOwned_AndOnlyGameplayEffectRuntimeTicksDamage()
        {
            var store = new ComponentStore();
            store.AddPlayer(0, 10f, 1f, 1f, 1);
            int target = store.AddEnemy(0, 0, 1f, 20f, 20f, 1f, 1, 1);
            var buff = new BuffSystem(store, 0);
            buff.ApplyDot(target, 4f, 2);
            Assert.True(store.TryGetActiveEffectAt(target, 0, out var active, out var definition, out _));
            Assert.True(active.RuntimeOwned);
            Assert.Empty(definition.Modifiers);
            Assert.Equal(EffectType.Periodic, definition.Type);

            buff.Update(1f);
            buff.ResolveDotDamage();
            Assert.Equal(20f, store.EnemyHealth[target], 3);

            store.GameplayEffectsRuntime.Tick(1f, ClockId.Combat);
            Assert.Equal(16f, store.EnemyHealth[target], 3);
        }

        private static void AddWithPolicies(ComponentStore store, int targetId, FirstTickPolicy firstTick, CatchUpPolicy catchUp)
        {
            var application = LegacyEffectAdapter.CreateApplication(
                GameplayEffectDef.Periodic("policy-" + targetId, -1, 1f, 10f, 1f),
                default(EntityHandle), store.GetEntityHandle(targetId));
            var runtime = application.Runtime;
            runtime.FirstTick = firstTick;
            runtime.CatchUp = catchUp;
            application = new GameplayEffectApplication(application.Definition, application.LegacySnapshot, runtime);
            Assert.True(store.TryAddGameplayEffect(targetId, application, out _));
        }

    }
}
