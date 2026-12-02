using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Text.Json;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Core.GAS;

namespace BattleSystemECS.Tests.Features.Skills
{
    /// <summary>
    /// Round 144 — HeroSkillSystem tests.
    /// Covers slot config loading, cooldown gating, deployment gate, fast-path sentinel,
    /// and the embedded JSON parser. No side effects on the global filesystem (all
    /// parser tests use the in-memory Parse(string) overload).
    /// </summary>
    public class HeroSkillSystemTests : BattleTestBase
    {
        // ─── Parser tests (no IO, no store) ─────────────────────────────────

        [Fact]
        public void Initialize_InvalidSlotRejectsWholeFileInsteadOfPartiallyApplyingValidEntries()
        {
            Config.SkillDefs.Add(new SkillConfig { Name = "Cross Slash", Cooldown = 7f });
            string tmp = Path.Combine(Path.GetTempPath(), "hero_skills_invalid_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(tmp,
                    "{\"Skills\":[{\"SlotIndex\":0,\"SkillName\":\"Cross Slash\"},{\"SlotIndex\":4,\"SkillName\":\"Cross Slash\"}]}");
                var sys = new HeroSkillSystem(Store, 0, tmp, Config);

                sys.Initialize();

                Assert.False(sys.HasAnyConfiguredSkill());
                Assert.Equal(-1, sys.GetHeroSkillId(0, 0));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        // ─── System tests (use real store + minimal config) ──────────────────

        private void ConfigureDefaultSkills()
        {
            Config.Skills.Add(new SkillConfig { Name = "Cross Slash", Cooldown = 5f });
            Config.Skills.Add(new SkillConfig { Name = "Mega Explosion", Cooldown = 10f });
        }

        /// <summary>
        /// 文件内共享反射 helper：直接配置 (hero, slot) 的技能 id / 冷却（生产未提供写接口，
        /// 反射点统一集中在此，后续生产补测缝时删除）。字段名用 nameof 防重命名。
        /// </summary>
        private static void ConfigureSkillSlot(
            HeroSkillSystem sys, int hero, int slot, int skillId, float maxCooldown, float cooldown,
            bool markConfigured = false)
        {
            const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
            // 私有字段 nameof 在类外不可用，保留字符串（反射点）。
            var idField = typeof(HeroSkillSystem).GetField("_heroSkillIds", Flags);
            var storeField = typeof(HeroSkillSystem).GetField("store", Flags);
            var maxField = typeof(HeroSkillSystem).GetField("_heroSkillCooldownMax", Flags);
            var anyField = typeof(HeroSkillSystem).GetField("_anySkillConfigured", Flags);

            var ids = (int[])idField!.GetValue(sys)!;
            var store = (ComponentStore)storeField!.GetValue(sys)!;
            var cds = store.HeroSkillCooldown.States;
            var maxs = (float[])maxField!.GetValue(sys)!;
            int flat = hero * HeroSkillSystem.MAX_HERO_SKILLS + slot;
            ids[flat] = skillId;
            maxs[flat] = maxCooldown;
            var state = cds[flat];
            state.Cooldown = cooldown;
            cds[flat] = state;
            if (markConfigured) anyField!.SetValue(sys, true);
        }

        [Fact]
        public void Trigger_SucceedsAndFlipsCooldownWhenReady()
        {
            var strictConfig = GameConfigLoader.LoadStrictCatalog(Renderer);
            var binding = FindStrictBinding(strictConfig, ability =>
                HasExecution(strictConfig, ability, ExecutionOperation.ApplyHeal));
            int playerId = Player(p => p.EntityId = 0);
            var sys = new HeroSkillSystem(Store, playerId, "Data/Configs/hero_skills.json", strictConfig);
            sys.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            sys.Initialize();
            Store.HeroIsDeployed[0] = true;
            Assert.Equal(binding.Ability.Id.Value, sys.GetHeroSkillId(0, binding.Slot));
            Assert.True(sys.TriggerHeroSkill(0, binding.Slot));
            Assert.Equal(binding.Ability.Cooldown, sys.GetHeroSkillCooldown(0, binding.Slot), 3);
        }

        // ─── SkillDefs 优先解析（接线：Data/Configs/skills.json 共享技能表）─────────

        /// <summary>
        /// 同名技能同时存在于 SkillDefs（共享定义表）与 Skills（玩家技能栏）时，
        /// Initialize 的名称解析必须命中 SkillDefs 条目（冷却取自精选定义）。
        /// 接线前 SkillDefs 不存在，hero_skills.json 引用的精选技能名永远解析失败。
        /// </summary>
        [Fact]
        public void StrictCatalog_HeroesUsingSameSlotKeepIndependentCooldowns()
        {
            var config = GameConfigLoader.LoadStrictCatalog(Renderer);
            var binding = FindStrictBinding(config, ability =>
                HasExecution(config, ability, ExecutionOperation.ApplyHeal));
            int playerId = Player(p => { p.EntityId = 0; p.Health = 100f; });
            var sys = new HeroSkillSystem(Store, playerId, "Data/Configs/hero_skills.json", config);
            sys.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            sys.Initialize();
            Store.HeroIsDeployed[0] = true;
            Store.HeroIsDeployed[1] = true;
            Assert.True(sys.TriggerHeroSkill(1, binding.Slot));
            Assert.Equal(0f, sys.GetHeroSkillCooldown(0, binding.Slot));
            Assert.Equal(binding.Ability.Cooldown, sys.GetHeroSkillCooldown(1, binding.Slot));
            Assert.False(sys.TriggerHeroSkill(1, binding.Slot));
            Assert.True(sys.TriggerHeroSkill(0, binding.Slot));
            Assert.Equal(binding.Ability.Cooldown, sys.GetHeroSkillCooldown(0, binding.Slot));
        }

        private static (int Slot, AbilityDefinition Ability) FindStrictBinding(GameConfig config,
            Func<AbilityDefinition, bool> predicate)
        {
            const string path = "Data/Configs/hero_skills.json";
            var bindings = HeroSkillSystem.HeroSkillsConfigLoader.Parse(File.ReadAllText(path), path);
            foreach (var binding in bindings.Skills ?? Enumerable.Empty<HeroSkillSystem.HeroSkillSlotEntry>())
                if (binding.SkillName != null && config.CompiledCatalog!.TryResolveAlias(binding.SkillName, out var id) &&
                    config.CompiledCatalog.TryGetAbility(id, out var ability) && predicate(ability))
                    return (binding.SlotIndex, ability);
            throw new Xunit.Sdk.XunitException("strict hero binding with requested typed behavior was not found");
        }

        private static bool HasExecution(GameConfig config, AbilityDefinition ability, ExecutionOperation operation) =>
            ability.Executions.Any(id => config.CompiledCatalog!.TryGetExecution(id, out var execution) &&
                execution.Operation == operation);
    }
}
