using System;
using System.Collections;
using System.Reflection;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public class AttributeOwnedCleanupTests
    {
        private static readonly AttributeKey Dense = new AttributeKey(0);
        private static readonly AttributeKey Sparse = new AttributeKey(1007);

        private static AttributeAggregator NewAggregator() => new AttributeAggregator(new AttributeSchema(new[]
        {
            new AttributeDefinition(Dense, "dense", AttributeDomain.Combat, 3f),
            new AttributeDefinition(Sparse, "sparse", AttributeDomain.Combat, 5f),
            new AttributeDefinition(new AttributeKey(-11), "negative", AttributeDomain.Combat, 7f),
            new AttributeDefinition(new AttributeKey(63), "last-bit", AttributeDomain.Combat, 9f),
        }));

        [Theory]
        [InlineData(42, 0)]
        [InlineData(42, 1007)]
        [InlineData(42, 63)]
        [InlineData(42, -11)]
        [InlineData(-3, 0)]
        [InlineData(1048576, 0)]
        public void ClearRemovesDirtyOnlyAndComputedOnlySlots(int id, int keyValue)
        {
            var agg = NewAggregator();
            var key = new AttributeKey(keyValue);
            agg.MarkDirty(id, key);
            Assert.Equal(1, agg.DirtyCount);
            agg.ClearEntity(id);
            Assert.Equal(0, agg.DirtyCount);

            agg.MarkDirty(id, key);
            Assert.NotEqual(-100f, agg.GetComputed(id, key, -100f));
            Assert.Equal(0, agg.DirtyCount);
            agg.SetBase(id + 1, key, 100f);
            agg.ClearEntity(id);
            Assert.Equal(-100f, agg.GetComputed(id, key, -100f));
            Assert.Equal(100f, agg.GetComputed(id + 1, key));
        }

        [Fact]
        public void ClearResetsMirrorAndReusedEntityCanWriteSameClampedValue()
        {
            var agg = NewAggregator();
            agg.SetBase(24, Dense, 25f);
            Assert.Equal(25f, agg.GetComputed(24, Dense));
            agg.ClearAllComputed();
            agg.ClearEntity(24);
            Assert.Equal(-1f, agg.GetComputed(24, Dense, -1f));
            Assert.False(agg.BaseMatches(24, Dense, 25f));
            agg.SetBase(24, Dense, 25f);
            Assert.Equal(1, agg.DirtyCount);
            Assert.Equal(25f, agg.GetComputed(24, Dense));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1007)]
        public void ModifierOnlySlotIsClearedButItsListSurvives(int keyValue)
        {
            var agg = NewAggregator();
            var key = new AttributeKey(keyValue);
            var def = new ModifierDefinition(key, AttributeModifierOp.Add, 10f);
            var old = agg.AddModifier(17, def);
            var other = agg.AddModifier(18, def);
            agg.AggregateDirty();
            agg.ClearAllComputed(); // modifier-only slot, without dirty or base
            var field = typeof(AttributeAggregator).GetField("_modifiers", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var modifiers = Assert.IsAssignableFrom<IDictionary>(field.GetValue(agg));
            var list = Assert.IsAssignableFrom<IList>(modifiers[(17, key)]);
            agg.ClearEntity(17);
            Assert.Same(list, modifiers[(17, key)]);
            Assert.Empty(list);
            Assert.False(agg.RemoveModifier(17, old));
            Assert.False(agg.RefreshModifier(17, old, 42f));
            Assert.True(agg.RefreshModifier(18, other, 20f));

            agg.MarkAllDirty(); // retained empty modifier slots are still marked as before
            agg.ClearEntity(17);
            Assert.Equal(1, agg.DirtyCount);
            var fresh = agg.AddModifier(17, def);
            Assert.NotEqual(old, fresh);
            Assert.Same(list, modifiers[(17, key)]);
            float baseValue = keyValue == 0 ? 3f : 5f;
            Assert.Equal(baseValue + 10f, agg.GetComputed(17, key));
            Assert.Equal(baseValue + 20f, agg.GetComputed(18, key));
        }
    }
}

