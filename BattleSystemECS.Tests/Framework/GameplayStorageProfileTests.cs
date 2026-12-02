using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class GameplayStorageProfileTests
    {
        private readonly ITestOutputHelper _output;

        public GameplayStorageProfileTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static List<ArrayProfile> CaptureArrays(ComponentStore store)
        {
            var profiles = new List<ArrayProfile>();
            FieldInfo[] fields = typeof(ComponentStore).GetFields(BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic);
            foreach (FieldInfo field in fields)
            {
                if (!(field.GetValue(store) is Array array) || array.LongLength < ComponentStore.MAX_ENTITIES)
                    continue;
                Type elementType = field.FieldType.GetElementType() ?? typeof(object);
                int elementSize = EstimateElementSize(elementType);
                profiles.Add(new ArrayProfile(
                    field.Name,
                    elementType.FullName ?? elementType.Name,
                    array.Rank,
                    array.LongLength,
                    elementSize <= 0 ? 0L : array.LongLength * elementSize,
                    Classify(field.Name)));
            }
            profiles.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
            return profiles;
        }

        private static string Classify(string name)
        {
            if (name == "AbilityCount") return "ability-capped-candidate";
            if (name == "ActiveEffects" || name == "ActiveEffectCount" || name == "_activeEffectHandles")
                return "legacy-effect-projection";
            if (name.StartsWith("EnemyPhase", StringComparison.Ordinal)) return "boss-phase-candidate";
            return "dense-existing";
        }

        private static int EstimateElementSize(Type type)
        {
            if (!type.IsValueType) return IntPtr.Size;
            if (type.IsEnum) type = Enum.GetUnderlyingType(type);
            if (type == typeof(bool) || type == typeof(byte) || type == typeof(sbyte)) return 1;
            if (type == typeof(char) || type == typeof(short) || type == typeof(ushort)) return 2;
            if (type == typeof(int) || type == typeof(uint) || type == typeof(float)) return 4;
            if (type == typeof(long) || type == typeof(ulong) || type == typeof(double)) return 8;
            try { return Marshal.SizeOf(type); }
            catch (ArgumentException) { return 0; }
        }

        private static (long ticks, double sum) MeasureActiveList(ComponentStore store, int repetitions)
        {
            double sum = 0d;
            var stopwatch = Stopwatch.StartNew();
            for (int repeat = 0; repeat < repetitions; repeat++)
            {
                ReadOnlySpan<int> ids = store.GetActiveEnemySpan();
                for (int i = 0; i < ids.Length; i++) sum += store.EnemyHealth[ids[i]];
            }
            stopwatch.Stop();
            return (stopwatch.ElapsedTicks, sum);
        }

        private static (long ticks, double sum) MeasureDenseScan(ComponentStore store, int repetitions)
        {
            double sum = 0d;
            var stopwatch = Stopwatch.StartNew();
            for (int repeat = 0; repeat < repetitions; repeat++)
            {
                for (int i = 0; i < ComponentStore.MAX_ENTITIES; i++)
                    if (store.EnemyActive[i]) sum += store.EnemyHealth[i];
            }
            stopwatch.Stop();
            return (stopwatch.ElapsedTicks, sum);
        }

        public sealed class ArrayProfile
        {
            public string Name { get; }
            public string ElementType { get; }
            public int Rank { get; }
            public long Elements { get; }
            public long EstimatedPayloadBytes { get; }
            public string Category { get; }

            public ArrayProfile(string name, string elementType, int rank, long elements,
                long estimatedPayloadBytes, string category)
            {
                Name = name;
                ElementType = elementType;
                Rank = rank;
                Elements = elements;
                EstimatedPayloadBytes = estimatedPayloadBytes;
                Category = category;
            }
        }
    }
}
