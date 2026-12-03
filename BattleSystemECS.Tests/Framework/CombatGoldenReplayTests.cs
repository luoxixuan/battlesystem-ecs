using System;
using System.Collections.Generic;
using System.Linq;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>使用真实 FrameScheduler.Tick 入口的战斗 golden 场景。</summary>
    public sealed class CombatGoldenReplayTests : BattleTestBase
    {
        [Fact]
        public void SameFrameFourteenHits_EmitsFourteenDamageEventsForSameTarget()
        {
            var events = new RecordingEventBus();
            int playerId = Player(p => { p.Health = 1000f; });
            int enemyId = Enemy(e => { e.X = 0f; e.Y = 0f; e.Health = 1000f; e.MaxHealth = 1000f; });
            for (int i = 0; i < 14; i++)
            {
                int towerId = RawTower(0, 0, TowerType.Basic, damage: 1f, range: 2, speed: 1f);
                Store.TowerCritChance[towerId] = 0f;
                Store.TowerDamageVariance[towerId] = 0f;
            }
            var scheduler = new FrameScheduler(Store, Config, events);
            var attack = new Systems.TowerAttackSystem(Store, Renderer, null, 10, new EventBus(), events);
            scheduler.Combat.TowerAttack = attack;
            scheduler.CombatSetup.TowerAttack = attack;
            RebuildGrid();
            SealDirect(scheduler);
            scheduler.Tick(1f, 0);
            scheduler.Tick(0f, 1);
            Assert.Equal(14, events.DamageTargets.Count);
            Assert.All(events.DamageTargets, id => Assert.Equal(enemyId, id));
            Assert.Equal(14, events.Events.Count);
            Assert.All(events.Events, kind => Assert.Equal("damage", kind));
            Assert.Equal(986f, Store.EnemyHealth[enemyId]);
            Assert.Equal(0, Store.TotalKills);
            Assert.True(Store.IsPlayerAlive(playerId));
        }

        [Fact]
        public void BulletTime_PoisonUsesCombatClock_AtFullTickRate()
        {
            Player(p => { p.Health = 1000f; });
            int enemyId = Enemy(e => { e.Health = 100f; e.MaxHealth = 100f; });
            var buff = new Systems.BuffSystem(Store, 0, Renderer);
            var poison = Core.GAS.GameplayEffectDef.Periodic("Poison", Core.GAS.AttributeSetDefinitions.ENEMY_HEALTH, 10f, 2f, 1f);
            buff.ApplyDot(enemyId, poison);
            var scheduler = new FrameScheduler(Store, Config);
            scheduler.SkillBuff.Buff = buff;
            Store.PlayerBulletTimeTurnsLeft[0] = 2f;
            Store.PlayerBulletTimeScale[0] = 0.25f;
            SealDirect(scheduler);
            scheduler.Tick(1f, 0);
            scheduler.Tick(1f, 1);
            Assert.Equal(80f, Store.EnemyHealth[enemyId]);
        }

        [Fact]
        public void BulletTime_TowerAttackUsesCombatClock_AndHitsNormally()
        {
            Player(p => { p.Health = 1000f; });
            int enemyId = Enemy(e => { e.X = 0f; e.Y = 0f; e.Health = 300f; e.MaxHealth = 300f; });
            int towerId = RawTower(0, 0, TowerType.Basic, damage: 100f, range: 2, speed: 1f);
            Store.TowerCritChance[towerId] = 0f;
            Store.TowerDamageVariance[towerId] = 0f;
            var scheduler = new FrameScheduler(Store, Config);
            var attack = new Systems.TowerAttackSystem(Store, Renderer);
            scheduler.Combat.TowerAttack = attack;
            scheduler.CombatSetup.TowerAttack = attack;
            Store.PlayerBulletTimeTurnsLeft[0] = 2f;
            Store.PlayerBulletTimeScale[0] = 0.25f;
            RebuildGrid();
            SealDirect(scheduler);
            scheduler.Tick(1f, 0);
            scheduler.Tick(0f, 1);
            Assert.Equal(200f, Store.EnemyHealth[enemyId]);
        }

        [Fact]
        public void WaveFrame_ReplaysOnFreshStores_WithExpectedKillRewardAndEvents()
        {
            // Bug 回归：重放必须使用独立初态，并保留真实减伤、死亡与奖励事实。
            ReplaySnapshot first = RunWaveFrameOnFreshWorld();
            ReplaySnapshot second = RunWaveFrameOnFreshWorld();
            Assert.NotSame(first.SourceStore, second.SourceStore);
            Assert.Equal(first, second);
            Assert.Equal(0, first.ActiveEnemyCount);
            Assert.Empty(first.ActiveEnemyIds);
            Assert.Equal(1, first.Kills);
            Assert.Equal(7f, first.Gold);
            Assert.Equal(0f, first.EnemyHealth);
            Assert.Equal(first.ExpectedMitigatedDamage, Assert.Single(first.DamageAmounts), 3);
            Assert.True(first.ExpectedMitigatedDamage > first.InitialEnemyHealth);
            Assert.Equal(new[] { "damage", "killed", "destroyed" }, first.Events);
            Assert.Equal(new[]
            {
                "HitConfirmed", "DamageApplied", "DeathQueued", "KillConfirmed"
            }, first.DamageFactTypes);
            Assert.Equal(new[] { "ResourceChanged" }, first.ResourceFactTypes);
            Assert.Single(first.DamageFacts.Select(fact => fact.Sequence).Distinct());
            Assert.Equal(first.DamageFacts[0].Sequence, first.ResourceFacts[0].Sequence);
            Assert.True(first.DamageFacts[0].Sequence > 0L);
            Assert.Equal(first.DamageFacts, second.DamageFacts);
            Assert.Equal(first.ResourceFacts, second.ResourceFacts);
            Assert.Equal(0, first.PendingDamageRequests);
            Assert.Equal(0, first.PendingResourceRequests);
        }

        [Fact]
        public void TowerFrame_MitigationLayersEachReduceNonLethalDamage()
        {
            // Bug 回归：护甲、类型抗性和通用抗性必须分别贡献，不能被致死裁剪掩盖。
            const float injectedDamage = 100f;
            const float injectedArmor = 0.25f;
            const float injectedMagicResistance = 0.5f;
            const float injectedGenericResistance = 0.2f;
            const float conversionRatio = 0.5f;

            float control = RunNonLethalTowerFrame(0f, 0f, 0f, conversionRatio);
            float withArmor = RunNonLethalTowerFrame(injectedArmor, 0f, 0f, conversionRatio);
            float withTyped = RunNonLethalTowerFrame(injectedArmor, injectedMagicResistance, 0f, conversionRatio);
            float withGeneric = RunNonLethalTowerFrame(injectedArmor, injectedMagicResistance,
                injectedGenericResistance, conversionRatio);

            float expectedControl = injectedDamage;
            float expectedWithArmor = injectedDamage * (1f - conversionRatio) * (1f - injectedArmor)
                + injectedDamage * conversionRatio;
            float expectedWithTyped = injectedDamage * (1f - conversionRatio) * (1f - injectedArmor)
                + injectedDamage * conversionRatio * (1f - injectedMagicResistance);
            float expectedWithGeneric = expectedWithTyped * (1f - injectedGenericResistance);

            Assert.Equal(expectedControl, control, 3);
            Assert.Equal(expectedWithArmor, withArmor, 3);
            Assert.Equal(expectedWithTyped, withTyped, 3);
            Assert.Equal(expectedWithGeneric, withGeneric, 3);
            Assert.True(control > withArmor);
            Assert.True(withArmor > withTyped);
            Assert.True(withTyped > withGeneric);
        }

        [Fact]
        public void BulletTime_WeatherUsesEnemyClock_ScalingDamageByQuarter()
        {
            Player(p => { p.Health = 1000f; });
            Config.Levels.Clear();
            Config.Weather.Types["Sandstorm"] = new WeatherTypeConfig { EnemyDotPct = 0.005f, MinIntensity = 1f, MaxIntensity = 1f, DefaultDuration = 10f };
            int enemyId = Enemy(e => { e.Health = 100f; e.MaxHealth = 100f; });
            var weather = new Systems.WeatherSystem(Store, Config);
            weather.ForceWeather(0, WeatherConfig.Sandstorm, 1f, 10f);
            var scheduler = new FrameScheduler(Store, Config);
            scheduler.PreGame.Weather = weather;
            Store.PlayerBulletTimeTurnsLeft[0] = 2f;
            Store.PlayerBulletTimeScale[0] = 0.25f;
            SealDirect(scheduler);
            scheduler.Tick(1f, 0);
            Assert.Equal(99.875f, Store.EnemyHealth[enemyId], 3);
        }

        private ReplaySnapshot RunWaveFrameOnFreshWorld()
        {
            using var world = new TestWorld();
            var events = new RecordingEventBus();
            const float injectedTowerDamage = 100f;
            const float injectedArmor = 0.25f;
            const float injectedMagicResistance = 0.5f;
            const float injectedGenericResistance = 0.2f;
            const float injectedConversionRatio = 0.5f;
            const float injectedEnemyHealth = 45f;
            const int injectedGoldReward = 7;
            float expectedMitigatedDamage = injectedTowerDamage * (1f - injectedConversionRatio) * (1f - injectedArmor)
                + injectedTowerDamage * injectedConversionRatio * (1f - injectedMagicResistance);
            expectedMitigatedDamage *= 1f - injectedGenericResistance;
            int playerId = world.Player(p => { p.Health = 100f; p.Gold = 0f; });
            int enemyId = world.Enemy(e =>
            {
                e.X = 5f; e.Y = 1f; e.Health = injectedEnemyHealth; e.MaxHealth = injectedEnemyHealth;
                e.Armor = injectedArmor; e.MagicResist = injectedMagicResistance;
                e.GoldReward = injectedGoldReward;
            });
            world.Store.EnemyDamageResistance[enemyId] = injectedGenericResistance;
            int towerId = world.Tower(5, 1, TowerType.Basic,
                t => { t.Damage = injectedTowerDamage; t.Range = 2; t.Speed = 1f; });
            world.Store.TowerCritChance[towerId] = 0f;
            world.Store.TowerDamageVariance[towerId] = 0f;
            world.Store.TowerDamageType[towerId] = DamageType.Physical;
            world.Store.TowerDamageConversionRatio[towerId] = injectedConversionRatio;
            world.Store.TowerConvertedDamageType[towerId] = DamageType.Magic;
            var scheduler = new FrameScheduler(world.Store, world.Config, events);
            var attack = new Systems.TowerAttackSystem(world.Store, world.Renderer, null, 10, new EventBus(), events);
            scheduler.Combat.TowerAttack = attack;
            scheduler.CombatSetup.TowerAttack = attack;
            scheduler.Phase = GameState.WavePhase;
            world.Store.RebuildSpatialGrid();
            SealDirect(scheduler);
            scheduler.Tick(1f, 0);
            var active = new List<int>(world.Store.ActiveEnemyIds);
            var damageFacts = Enumerable.Range(0, world.Store.DamageResolver.Events.Count)
                .Select(i => ResolverFact.From(world.Store.DamageResolver.Events.Get(i))).ToList();
            var resourceFacts = Enumerable.Range(0, world.Store.ResourceResolver.Events.Count)
                .Select(i => ResolverFact.From(world.Store.ResourceResolver.Events.Get(i))).ToList();
            return new ReplaySnapshot(world.Store, world.Store.GetActiveEnemyCount(), active, world.Store.TotalKills,
                world.Store.GetPlayerGold(playerId), world.Store.EnemyHealth[enemyId], events.Events,
                damageFacts, resourceFacts, world.Store.DamageResolver.PendingRequestCount,
                world.Store.ResourceResolver.PendingRequestCount, injectedEnemyHealth,
                expectedMitigatedDamage, events.DamageAmounts);
        }

        private static float RunNonLethalTowerFrame(float armor, float magicResistance,
            float genericResistance, float conversionRatio)
        {
            using var world = new TestWorld();
            var events = new RecordingEventBus();
            world.Player(p => p.Health = 100f);
            int enemyId = world.Enemy(e =>
            {
                e.X = 5f; e.Y = 1f; e.Health = 1000f; e.MaxHealth = 1000f;
                e.Armor = armor; e.MagicResist = magicResistance;
            });
            world.Store.EnemyDamageResistance[enemyId] = genericResistance;
            int towerId = world.Tower(5, 1, TowerType.Basic,
                t => { t.Damage = 100f; t.Range = 2; t.Speed = 1f; });
            world.Store.TowerCritChance[towerId] = 0f;
            world.Store.TowerDamageVariance[towerId] = 0f;
            world.Store.TowerDamageType[towerId] = DamageType.Physical;
            world.Store.TowerDamageConversionRatio[towerId] = conversionRatio;
            world.Store.TowerConvertedDamageType[towerId] = DamageType.Magic;
            var scheduler = new FrameScheduler(world.Store, world.Config, events);
            var attack = new Systems.TowerAttackSystem(world.Store, world.Renderer, null, 10,
                new EventBus(), events);
            scheduler.Combat.TowerAttack = attack;
            scheduler.CombatSetup.TowerAttack = attack;
            scheduler.Phase = GameState.WavePhase;
            world.Store.RebuildSpatialGrid();
            SealDirect(scheduler);
            scheduler.Tick(1f, 0);
            Assert.True(world.Store.EnemyActive[enemyId]);
            return Assert.Single(events.DamageAmounts);
        }

        private (SystemRegistry registry, FrameScheduler scheduler, int enemyId) MakeRegistryScenario(IBattleEventBus events)
        {
            Player(p => { p.Health = 1000f; p.Gold = 0f; });
            Config.Levels.Clear();
            Config.GlobalSkills.Add(new GlobalSkillDef { Name = "Meteor Strike", SkillType = (int)GlobalSkillType.MeteorStrike, ManaCost = 0f, Cooldown = 0f, DamagePct = 100f, MaxDamage = 10000f });
            int enemyId = Enemy(e => { e.X = 20f; e.Y = 20f; e.Health = 10f; e.MaxHealth = 10f; e.GoldReward = 7; });
            var registry = new SystemRegistry();
            registry.CreateAll(Store, Config, Renderer, 0, new StateMachine(), events);
            registry.WireDependencies(Store, 0);
            var scheduler = new FrameScheduler(Store, Config, events);
            registry.AssignToGroups(scheduler);
            return (registry, scheduler, enemyId);
        }

        private static void SealDirect(FrameScheduler scheduler)
        {
            if (!scheduler.IsCompositionSealed)
                scheduler.SealGraphComposition();
        }

        private sealed class RecordingEventBus : IBattleEventBus
        {
            public List<string> Events { get; } = new List<string>();
            public List<int> DamageTargets { get; } = new List<int>();
            public List<float> DamageAmounts { get; } = new List<float>();
            public List<string> KillEvents { get; } = new List<string>();
            public void OnEntityCreated(int entityId, float x, float y, string entityType) => Events.Add("created");
            public void OnTowerCreated(int entityId, float x, float y, TowerType towerType) { }
            public void OnEntityDestroyed(int entityId) { Events.Add("destroyed"); KillEvents.Add("destroyed"); }
            public void OnPositionChanged(int entityId, float x, float y) { }
            public void OnPositionsChanged(List<(int entityId, float x, float y)> changes) { }
            public void OnDamageDealt(int targetId, float amount, string damageType, bool isCritical) { Events.Add("damage"); DamageTargets.Add(targetId); DamageAmounts.Add(amount); }
            public void OnEntityKilled(int entityId, int killerId) { Events.Add("killed"); KillEvents.Add("killed"); }
            public void OnProjectileFired(float fromX, float fromY, float toX, float toY, float speed) { }
            public void OnWaveStarted(int waveNumber) { }
            public void OnGameOver(bool victory) { }
        }

        private sealed class ReplaySnapshot : IEquatable<ReplaySnapshot>
        {
            public ComponentStore SourceStore { get; }
            public int ActiveEnemyCount { get; }
            public List<int> ActiveEnemyIds { get; }
            public int Kills { get; }
            public float Gold { get; }
            public float EnemyHealth { get; }
            public List<string> Events { get; }
            public List<ResolverFact> DamageFacts { get; }
            public List<ResolverFact> ResourceFacts { get; }
            public List<string> DamageFactTypes => DamageFacts.Select(fact => fact.Type).ToList();
            public List<string> ResourceFactTypes => ResourceFacts.Select(fact => fact.Type).ToList();
            public int PendingDamageRequests { get; }
            public int PendingResourceRequests { get; }
            public float InitialEnemyHealth { get; }
            public float ExpectedMitigatedDamage { get; }
            public List<float> DamageAmounts { get; }
            public ReplaySnapshot(ComponentStore sourceStore, int count, List<int> ids, int kills, float gold,
                float hp, List<string> events, List<ResolverFact> damageFacts, List<ResolverFact> resourceFacts,
                int pendingDamageRequests, int pendingResourceRequests, float initialEnemyHealth,
                float expectedMitigatedDamage, List<float> damageAmounts)
            {
                SourceStore = sourceStore; ActiveEnemyCount = count; ActiveEnemyIds = new List<int>(ids); Kills = kills; Gold = gold;
                EnemyHealth = hp; Events = new List<string>(events); DamageFacts = new List<ResolverFact>(damageFacts);
                ResourceFacts = new List<ResolverFact>(resourceFacts); PendingDamageRequests = pendingDamageRequests;
                PendingResourceRequests = pendingResourceRequests;
                InitialEnemyHealth = initialEnemyHealth; ExpectedMitigatedDamage = expectedMitigatedDamage;
                DamageAmounts = new List<float>(damageAmounts);
            }
            public bool Equals(ReplaySnapshot? other) => other != null && ActiveEnemyCount == other.ActiveEnemyCount && Kills == other.Kills && Gold == other.Gold && EnemyHealth == other.EnemyHealth && InitialEnemyHealth == other.InitialEnemyHealth && ExpectedMitigatedDamage == other.ExpectedMitigatedDamage && PendingDamageRequests == other.PendingDamageRequests && PendingResourceRequests == other.PendingResourceRequests && ActiveEnemyIds.SequenceEqual(other.ActiveEnemyIds) && Events.SequenceEqual(other.Events) && DamageAmounts.SequenceEqual(other.DamageAmounts) && DamageFacts.SequenceEqual(other.DamageFacts) && ResourceFacts.SequenceEqual(other.ResourceFacts);
            public override bool Equals(object? obj) => Equals(obj as ReplaySnapshot);
            public override int GetHashCode() => HashCode.Combine(ActiveEnemyCount, Kills, Gold, EnemyHealth);
        }

        private sealed class ResolverFact : IEquatable<ResolverFact>
        {
            public string Type { get; }
            public long Sequence { get; }
            public long ParentSequence { get; }
            public int SourceIndex { get; }
            public int SourceGeneration { get; }
            public int TargetIndex { get; }
            public int TargetGeneration { get; }
            public int OwnerPlayerId { get; }

            private ResolverFact(Core.GAS.GameplayEvent fact)
            {
                Type = fact.Type.ToString(); Sequence = fact.Sequence; ParentSequence = fact.ParentSequence;
                SourceIndex = fact.Source.Index; SourceGeneration = fact.Source.Generation;
                TargetIndex = fact.Target.Index; TargetGeneration = fact.Target.Generation;
                OwnerPlayerId = fact.OwnerPlayerId;
            }

            public static ResolverFact From(Core.GAS.GameplayEvent fact) => new ResolverFact(fact);
            public bool Equals(ResolverFact? other) => other != null && Type == other.Type &&
                Sequence == other.Sequence && ParentSequence == other.ParentSequence &&
                SourceIndex == other.SourceIndex && SourceGeneration == other.SourceGeneration &&
                TargetIndex == other.TargetIndex && TargetGeneration == other.TargetGeneration &&
                OwnerPlayerId == other.OwnerPlayerId;
            public override bool Equals(object? obj) => Equals(obj as ResolverFact);
            public override int GetHashCode() => HashCode.Combine(Type, Sequence, ParentSequence, SourceIndex,
                SourceGeneration, TargetIndex, TargetGeneration, OwnerPlayerId);
        }
    }
}
