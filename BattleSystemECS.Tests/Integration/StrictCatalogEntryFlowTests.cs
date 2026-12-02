using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Integration
{
    public sealed class StrictCatalogEntryFlowTests : BattleTestBase
    {
        private static string HeroSkillsPath => Path.Combine(Directory.GetCurrentDirectory(), "Data", "Configs", "hero_skills.json");

        [Fact]
        public void EnemyGroupHealTargetsAllAlliesAndCapacityFailureIsAtomic()
        {
            var config = GameConfigLoader.LoadStrictCatalog(Renderer);
            int player = Player();
            int healer = Enemy(e => { e.X = 0f; e.Y = 0f; e.Health = 100f; e.MaxHealth = 100f; });
            int first = Enemy(e => { e.X = 1f; e.Y = 0f; e.Health = 20f; e.MaxHealth = 100f; });
            int second = Enemy(e => { e.X = 0f; e.Y = 1f; e.Health = 30f; e.MaxHealth = 200f; });
            var system = new EnemyAbilitySystem(Store, Renderer, player, config);
            system.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            var healDef = FindEnemyAbility(config, ExecutionOperation.ApplyHeal,
                (source, _) => source.AoeRadius > 0f).Source;

            system.EnqueueAbility(healer, healDef.Id);
            system.ExecuteAbilities();

            Assert.Equal(20f + 100f * healDef.HealAmount, Store.EnemyHealth[first], 3);
            Assert.Equal(30f + 200f * healDef.HealAmount, Store.EnemyHealth[second], 3);
            float firstAfter = Store.EnemyHealth[first];
            float secondAfter = Store.EnemyHealth[second];
            system.EnqueueAbility(healer, healDef.Id);
            system.ExecuteAbilities();
            Assert.Equal(firstAfter, Store.EnemyHealth[first]);
            Assert.Equal(secondAfter, Store.EnemyHealth[second]);

            using var blockedStore = new ComponentStore();
            blockedStore.AddPlayer(0, 10f, 1f, 1f, 1);
            int blockedHealer = blockedStore.AddEnemy(0, 0f, 0f, 100f, 100f, 1f, 1, 1);
            int blockedFirst = blockedStore.AddEnemy(0, 1f, 0f, 20f, 100f, 1f, 1, 1);
            int blockedSecond = blockedStore.AddEnemy(0, 0f, 1f, 30f, 100f, 1f, 1, 1);
            blockedStore.EnemyHealth[blockedFirst] = 20f;
            blockedStore.EnemyMaxHealth[blockedFirst] = 100f;
            blockedStore.EnemyHealth[blockedSecond] = 30f;
            blockedStore.EnemyMaxHealth[blockedSecond] = 200f;
            blockedStore.ResourceResolver.EnableDeferred(true);
            var playerHandle = blockedStore.GetEntityHandle(0);
            for (int i = 0; i < ResourceResolver.MaxPendingRequests - 1; i++)
                Assert.True(blockedStore.ResourceResolver.TryApply(new ResourceRequest(playerHandle, playerHandle,
                    new AttributeKey(7), 1f, i + 1, ownerPlayerId: 0)).Accepted);
            var blockedSystem = new EnemyAbilitySystem(blockedStore, Renderer, 0, config);
            blockedSystem.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            blockedSystem.EnqueueAbility(blockedHealer, healDef.Id);
            blockedSystem.ExecuteAbilities();
            Assert.Equal(20f, blockedStore.EnemyHealth[blockedFirst]);
            Assert.Equal(30f, blockedStore.EnemyHealth[blockedSecond]);
            blockedStore.BeginFrame();
            blockedSystem.EnqueueAbility(blockedHealer, healDef.Id);
            blockedSystem.ExecuteAbilities();
            blockedStore.ResourceResolver.CommitBoundary(DamageCommitBoundary.GameplayResolve);
            Assert.Equal(20f + 100f * healDef.HealAmount, blockedStore.EnemyHealth[blockedFirst], 3);
            Assert.Equal(30f + 200f * healDef.HealAmount, blockedStore.EnemyHealth[blockedSecond], 3);
        }

        [Fact]
        public void HeroEntriesReachResourceDamageDeathAndPresentationThroughProductionTick()
        {
            var config = GameConfigLoader.LoadStrictCatalog(Renderer);
            int player = Player(p => { p.Health = 100f; p.X = 0f; p.Y = 0f; p.AttackDamage = 1f; });
            Store.PlayerCurrentHealth[player] = 40f;
            Store.PlayerMana[player] = 100f;
            int enemy = Enemy(e => { e.X = 0f; e.Y = 1f; e.Health = 100f; e.MaxHealth = 100f; e.Damage = 0f; e.MoveSpeed = 0f; e.GoldReward = 7; });
            float expectedReward = Store.EnemyGoldReward[enemy];
            var events = new RecordingBattleEventBus();
            var registry = new SystemRegistry();
            registry.CreateAll(Store, config, Renderer, player, new StateMachine(), events);
            registry.WireDependencies(Store, player);
            var scheduler = new FrameScheduler(Store, config, events);
            registry.AssignToGroups(scheduler);
            scheduler.Phase = GameState.WavePhase;
            Store.HeroIsDeployed[0] = true;
            var heal = FindHeroBinding(config, ability => ability.Targeting.Relation == RelationFilter.Self &&
                HasPayload(config, ability, EffectPayloadKind.Heal));
            var damage = FindHeroBinding(config, ability => ability.Targeting.Relation == RelationFilter.Enemies &&
                ability.Effects.Count == 0 && HasPayload(config, ability, EffectPayloadKind.Damage));

            Assert.True(registry.HeroSkill!.RequestHeroSkill(0, heal.Slot));
            scheduler.Tick(0.016f, 0);
            Assert.True(Store.PlayerCurrentHealth[player] > 40f);
            Store.EnemyInvulnFramesLeft[enemy] = 0;
            Store.EnemyBlinkIFramesLeft[enemy] = 0f;
            Store.EnemyHealth[enemy] = 10f;
            Store.PlayerMana[player] = 100f;
            Assert.Equal(damage.Ability.Id.Value, registry.HeroSkill.GetHeroSkillId(0, damage.Slot));
            Assert.True(registry.HeroSkill.IsHeroSkillReady(0, damage.Slot));
            Assert.True(registry.HeroSkill.RequestHeroSkill(0, damage.Slot));
            scheduler.Tick(0.016f, 1);
            Assert.True(registry.HeroSkill.LastActivation.Accepted,
                $"activation={registry.HeroSkill.LastActivation.Reason}; effects={damage.Ability.Effects.Count}; executions={damage.Ability.Executions.Count}; damage={Store.DamageResolver.LastRejection}; pending={Store.DamageResolver.PendingRequestCount}; mana={Store.PlayerMana[player]}");

            Assert.False(Store.EnemyActive[enemy]);
            Assert.Equal(1, Store.TotalKills);
            Assert.True(Store.PlayerGold[player] >= expectedReward);
            Assert.True(events.KillEvents.Count >= 2);
            Assert.Equal(new[] { "killed", "destroyed" }, events.KillEvents.Take(2));
            Assert.NotEqual(heal.Ability.Id, damage.Ability.Id);
        }

        [Fact]
        public void WaveRequestsDoNotLeakAcrossBuildBoundaryIntoNextWave()
        {
            var config = GameConfigLoader.LoadStrictCatalog(Renderer);
            int player = Player(p => { p.X = 0f; p.Y = 10f; p.AttackDamage = 100f; p.AttackRange = 0f; });
            Store.PlayerMana[player] = Store.PlayerMaxMana[player] = 10000f;
            int enemy = Enemy(e => { e.X = 0f; e.Y = 10f; e.Health = 100f; e.MaxHealth = 100f; e.Damage = 10f; e.MoveSpeed = 0f; });
            int tower = RawTower(0, 10, damage: 100f, range: 20);
            var events = new RecordingBattleEventBus();
            var (registry, scheduler) = CreateProduction(config, player, events);
            scheduler.Combat.PlayerTowerAttack = null;
            scheduler.Combat.TowerAttack = null;
            scheduler.AI.EnemyAI = null;
            var damage = FindCatalogAbility(config, ability => config.TryGetSkillById(ability.Id.Value) != null &&
                ability.Targeting.Relation == RelationFilter.Enemies && HasPayload(config, ability, EffectPayloadKind.Damage));
            Store.SetTowerActiveSkill(tower, damage.Id.Value, damage.Cooldown);
            Store.HeroIsDeployed[0] = true;
            var enemyAbility = FindEnemyAbility(config, ExecutionOperation.ApplyDamage).Source;
            int heroSlot = FindHeroBinding(config, _ => true).Slot;

            Assert.True(registry.Skill!.RequestCatalogAbility(damage.Id));
            Assert.True(registry.TowerActiveSkill!.RequestTowerActive(tower));
            Assert.True(registry.HeroSkill!.RequestHeroSkill(0, heroSlot));
            registry.EnemyAbility!.EnqueueAbility(enemy, enemyAbility.Id);
            Store.PlayerGlobalSkillPressed[player] = true;
            scheduler.Phase = GameState.BuildPhase;
            scheduler.Tick(0.016f, 0);
            scheduler.Phase = GameState.WavePhase;
            float enemyHealth = Store.EnemyHealth[enemy];
            float playerHealth = Store.PlayerCurrentHealth[player];

            scheduler.Tick(0.016f, 1);

            Assert.Equal(enemyHealth, Store.EnemyHealth[enemy]);
            Assert.Equal(playerHealth, Store.PlayerCurrentHealth[player]);
            Assert.Equal(0f, Store.TowerActiveCooldown[tower]);
            Assert.False(registry.Skill.LastCatalogActivation.Accepted);
            Assert.False(registry.TowerActiveSkill.LastActivation.Accepted);
            Assert.False(registry.HeroSkill.LastActivation.Accepted);
            Assert.False(Store.PlayerGlobalSkillPressed[player]);
        }

        private (SystemRegistry Registry, FrameScheduler Scheduler) CreateProduction(GameConfig config, int player,
            IBattleEventBus events)
        {
            var registry = new SystemRegistry();
            registry.CreateAll(Store, config, Renderer, player, new StateMachine(), events);
            registry.WireDependencies(Store, player);
            var scheduler = new FrameScheduler(Store, config, events);
            registry.AssignToGroups(scheduler);
            scheduler.Phase = GameState.WavePhase;
            return (registry, scheduler);
        }

        private static AbilityDefinition FindCatalogAbility(GameConfig config, Func<AbilityDefinition, bool> predicate) =>
            config.CompiledCatalog!.AbilityDefinitions.First(predicate);

        private static (EnemyAbilityDef Source, AbilityDefinition Ability) FindEnemyAbility(GameConfig config,
            ExecutionOperation operation, Func<EnemyAbilityDef, AbilityDefinition, bool>? predicate = null)
        {
            foreach (var source in config.EnemyAbilities)
            {
                if (!config.CompiledCatalog!.TryResolveAlias(source.Id, out var id) ||
                    !config.CompiledCatalog.TryGetAbility(id, out var ability) ||
                    predicate != null && !predicate(source, ability)) continue;
                if (ability.Executions.Any(executionId =>
                        config.CompiledCatalog.TryGetExecution(executionId, out var execution) &&
                        execution.Operation == operation)) return (source, ability);
            }
            throw new Xunit.Sdk.XunitException($"Missing enemy ability operation {operation}");
        }

        private static (int Slot, AbilityDefinition Ability) FindHeroBinding(GameConfig config,
            Func<AbilityDefinition, bool> predicate)
        {
            var bindings = HeroSkillSystem.HeroSkillsConfigLoader.Parse(File.ReadAllText(HeroSkillsPath), HeroSkillsPath);
            foreach (var binding in bindings.Skills ?? Enumerable.Empty<HeroSkillSystem.HeroSkillSlotEntry>())
            {
                if (binding.SkillName != null && config.CompiledCatalog!.TryResolveAlias(binding.SkillName, out var id) &&
                    config.CompiledCatalog.TryGetAbility(id, out var ability) && predicate(ability))
                    return (binding.SlotIndex, ability);
            }
            throw new Xunit.Sdk.XunitException("Missing hero binding for requested catalog behavior");
        }

        private static bool HasPayload(GameConfig config, AbilityDefinition ability, EffectPayloadKind payload) =>
            ability.Executions.Any(id => config.CompiledCatalog!.TryGetExecution(id, out var execution) && execution.Payload == payload);

        private void AssertStrictReject(Action<GameConfig> mutate, string expected)
        {
            var config = GameConfigLoader.LoadStrictCatalog(Renderer);
            mutate(config);
            var error = Assert.Throws<CatalogValidationException>(() =>
                GameConfigLoader.ValidateStrictReferences(config, config.CompiledCatalog!, HeroSkillsPath));
            Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
        }

        private sealed class RecordingBattleEventBus : IBattleEventBus
        {
            public List<string> KillEvents { get; } = new List<string>();
            public void OnEntityCreated(int entityId, float x, float y, string entityType) { }
            public void OnTowerCreated(int entityId, float x, float y, TowerType towerType) { }
            public void OnEntityDestroyed(int entityId) => KillEvents.Add("destroyed");
            public void OnPositionChanged(int entityId, float x, float y) { }
            public void OnPositionsChanged(List<(int entityId, float x, float y)> changes) { }
            public void OnDamageDealt(int targetId, float amount, string damageType, bool isCritical) { }
            public void OnEntityKilled(int entityId, int killerId) => KillEvents.Add("killed");
            public void OnProjectileFired(float fromX, float fromY, float toX, float toY, float speed) { }
            public void OnWaveStarted(int waveNumber) { }
            public void OnGameOver(bool victory) { }
        }
    }
}
