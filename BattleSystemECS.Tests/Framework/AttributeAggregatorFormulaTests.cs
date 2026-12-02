using System;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>P3 Lumio 属性公式：Percent 加项、Override 最终覆盖、未定义运算守卫。</summary>
    public sealed class AttributeAggregatorFormulaTests : BattleTestBase
    {
        private static readonly AttributeKey Damage = CatalogRegistries.DamageOutputMultiplier;
        private static readonly AttributeKey Attack = CatalogRegistries.AttackDamage;

        // 已退役的旧 Multiply 数值（1）；枚举不再有该成员，用强转模拟遗留数据。
        private const AttributeModifierOp RetiredMultiply = (AttributeModifierOp)1;

        private static ModifierDefinition Mod(AttributeKey key, AttributeModifierOp op, float value, int priority = 0)
            => new ModifierDefinition(key, op, value, priority);

        [Fact]
        public void TwoPercentBonusesSumToOnePointSixtyNotProduct()
        {
            var a = new AttributeAggregator();
            a.SetBase(1, Damage, 1f);
            a.AddModifier(1, Mod(Damage, AttributeModifierOp.Percent, 0.30f));
            a.AddModifier(1, Mod(Damage, AttributeModifierOp.Percent, 0.30f));
            float computed = a.GetComputed(1, Damage);
            Assert.Equal(1.60f, computed, 5);
            Assert.NotEqual(1.69f, computed, 5);

            a.SetBase(1, Damage, 10f);
            Assert.Equal(16f, a.GetComputed(1, Damage), 5);
            Assert.NotEqual(10.60f, a.GetComputed(1, Damage), 5);
        }

        [Fact]
        public void OverrideIgnoresAddAndPercentEvenAtNineNineNine()
        {
            var a = new AttributeAggregator();
            a.SetBase(1, Damage, 10f);
            a.AddModifier(1, Mod(Damage, AttributeModifierOp.Add, 5f, 10));
            a.AddModifier(1, Mod(Damage, AttributeModifierOp.Percent, 0.30f, 10));
            a.AddModifier(1, Mod(Damage, AttributeModifierOp.Override, 999f, 0));
            Assert.Equal(999f, a.GetComputed(1, Damage), 5);
        }

        [Fact]
        public void AddModifier_RejectsRetiredMultiplyOperationAtRuntime()
        {
            var a = new AttributeAggregator();
            a.SetBase(1, Damage, 1f);
            var error = Assert.Throws<InvalidOperationException>(
                () => a.AddModifier(1, Mod(Damage, RetiredMultiply, 1.1f)));
            Assert.Contains("Unsupported", error.Message, StringComparison.Ordinal);
            Assert.Equal(1f, a.GetComputed(1, Damage), 5);

            using (var store = new ComponentStore())
            {
                store.AddPlayer(0, 10f, 1f, 1f, 1);
                Assert.Throws<InvalidOperationException>(() =>
                    store.AddAttributeModifier(0, new ModifierDefinition(Attack, RetiredMultiply, 2f)));
            }
        }

    }
}
