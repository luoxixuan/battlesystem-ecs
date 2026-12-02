using BattleSystemECS.Core.GAS;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class CatalogEntryBehaviorMatrixTests : BattleTestBase
    {
        [Fact]
        public void SkillUnknownCatalogIdRejectsWithoutCooldown()
        {
            int player = Player();
            var skill = new SkillSystem(Store, Renderer, player, Config);
            skill.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            var result = skill.TryActivateCatalogAbility(new AbilityId(9999));
            Assert.False(result.Accepted);
            Assert.Equal(AbilityActivationRejectReason.UnsupportedDefinition, result.Reason);
            Assert.Equal(0, Store.AbilityCount[player]);
        }

        [Fact]
        public void GlobalInsufficientManaRejectsWithoutResourceOrCooldownWrite()
        {
            int player = Player();
            Config.GlobalSkills.Add(new GlobalSkillDef { Name = "matrix-global", ManaCost = 50f, Cooldown = 7f });
            var global = new GlobalSkillSystem(Store, Config, Renderer, player);
            global.SetTurn(0);
            float mana = Store.PlayerMana[player];
            Assert.False(global.TryActivateGlobalSkill(0));
            Assert.Equal(mana, Store.PlayerMana[player]);
            Assert.Equal(0f, Store.PlayerGlobalSkillCooldown[player * 8]);
        }

        [Fact]
        public void EnemyStrictUnsupportedDefinitionRejectsWithoutStateMutation()
        {
            int enemy = Enemy();
            Config.StrictCatalogReferences = true;
            Config.CompiledCatalog = CatalogCompiler.CreateEmpty();
            Config.EnemyAbilities.Add(new EnemyAbilityDef { Id = "matrix-unsupported", Name = "matrix-unsupported", AbilityType = "buff_allies", DamageMultiplier = 2f, BuffDuration = 10 });
            var system = new EnemyAbilitySystem(Store, Renderer, 0, Config);
            system.EnqueueAbility(enemy, "matrix-unsupported");
            system.ExecuteAbilities();
            Assert.True(Store.EnemyActive[enemy]);
            Assert.True(Renderer.HasLogContaining("UnsupportedDefinition"));
        }

    }
}
