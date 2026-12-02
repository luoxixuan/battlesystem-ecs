using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using BattleSystemECS.Config;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class CuratedAbilitySemanticTests
    {
        private static void AssertMultiplier(GameplayCatalog catalog, string name, float value)
        {
            var ability = Find(catalog, name);
            Assert.Contains(ability.Executions, id => catalog.Executions[id.Value].Magnitude == value && catalog.Executions[id.Value].MagnitudeSource == MagnitudeSource.Multiplier && catalog.Executions[id.Value].Stage == DamageAmountStage.LegacyMultiplier);
        }

        private static void AssertPayload(GameplayCatalog catalog, string name, EffectPayloadKind payload, float magnitude, float duration, MagnitudeSource source, ExecutionOperation operation = ExecutionOperation.Default)
        {
            var ability = Find(catalog, name);
            Assert.Contains(ability.Executions, id => { var e = catalog.Executions[id.Value]; return e.Payload == payload && e.Magnitude == magnitude && e.Duration == duration && e.MagnitudeSource == source && (operation == ExecutionOperation.Default || e.Operation == operation); });
        }

        private static void AssertPeriodic(GameplayCatalog catalog, string name)
        {
            var ability = Find(catalog, name);
            Assert.Contains(ability.Effects, id =>
            {
                var e = catalog.Effects[id.Value];
                if (!e.Periodic.HasValue || e.Executions.Count == 0) return false;
                var exec = catalog.Executions[e.Executions[0].Value];
                return e.Periodic.Value.Magnitude == exec.Magnitude
                    && exec.Magnitude > 0f
                    && exec.MagnitudeSource == MagnitudeSource.Constant
                    && e.Duration > 0f
                    && e.Period > 0f;
            });
        }

        private static AbilityDefinition Find(GameplayCatalog catalog, string name) => catalog.AbilityDefinitions.First(a => a.Name == name);
    }
}
