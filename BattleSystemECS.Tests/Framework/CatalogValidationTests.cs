using System;
using System.Collections.Generic;
using BattleSystemECS.Core.GAS;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class CatalogValidationTests : IDisposable
    {
        private const string Path = "fixture/catalog.json";
        private readonly string _temp = System.IO.Directory.CreateTempSubdirectory("catalog-validation-").FullName;

        private static GameplayCatalog Make(AbilityDefinition ability, GameplayEffectDefinition[]? effects = null, ExecutionDefinition[]? executions = null)
        {
            return new GameplayCatalog(new[] { ability }, new[] { ability.Targeting }, effects ?? Array.Empty<GameplayEffectDefinition>(), executions ?? Array.Empty<ExecutionDefinition>(), Array.Empty<TriggerDefinition>(), Array.Empty<ModifierDefinition>(), new Dictionary<string, AbilityId> { [ability.Name] = ability.Id });
        }

        private static AbilityDefinition Ability(TargetingId targeting = default(TargetingId), EffectId[]? effects = null, ExecutionId[]? executions = null, ExecutorId executor = default(ExecutorId), ConsumerId consumer = default(ConsumerId))
        {
            return new AbilityDefinition(new AbilityId(0), "fixture-ability", new TargetingDefinition(targeting, TargetingShape.Single, 1, 1, 1, 1), ClockId.Combat, 1, GameplayPhaseMask.Wave, effects ?? Array.Empty<EffectId>(), Array.Empty<ModifierDefinition>(), executor, consumer, executions: executions);
        }

        [Fact] public void RejectsMissingTargetingReference() => AssertInvalid(Make(Ability(new TargetingId(9))), "targeting");
        [Fact]
        public void RejectsRetiredMultiplyOperationOnEffectModifier()
        {
            var modifier = new ModifierDefinition(new AttributeKey(0), (AttributeModifierOp)1, 1.1f);
            var effect = new GameplayEffectDefinition(new EffectId(0), EffectType.Duration, new[] { modifier }, 1f, 0f, ClockId.Combat, StackingBehavior.None, 1, RefreshPolicy.None, SourceDeathPolicy.Persist, EffectPayloadKind.GameplayEvent, new TagId(0), Array.Empty<ExecutionId>());
            var error = Assert.Throws<CatalogValidationException>(() =>
                CatalogValidator.Validate(Make(Ability(effects: new[] { new EffectId(0) }), new[] { effect }), Path));
            Assert.Contains(Path, error.Message, StringComparison.Ordinal);
            Assert.Contains("unsupported modifier operation", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        private static void AssertInvalid(GameplayCatalog catalog, string expected)
        {
            var error = Assert.Throws<CatalogValidationException>(() => CatalogValidator.Validate(catalog, Path));
            Assert.Contains(Path, error.Message, StringComparison.Ordinal);
            Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
        }

        public void Dispose() { if (System.IO.Directory.Exists(_temp)) System.IO.Directory.Delete(_temp, true); }
    }
}
