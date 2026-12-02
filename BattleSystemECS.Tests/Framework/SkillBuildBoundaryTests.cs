using System;
using System.Collections.Generic;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Content.Contracts;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class SkillBuildBoundaryTests : BattleTestBase
    {
        [Fact]
        public void BuildPhase_PublicCastIsRejectedAndCannotReachFirstWave()
        {
            // Bug 回归：BuildPhase 的公开 CastSkill 伤害请求必须在同帧边界消费。
            var events = new RecordingEventBus();
            Player(p => { p.Health = 1000f; p.X = 0f; p.Y = 0f; });
            Config.Levels.Clear();
            ConfigureDamageSkill();
            Config.ManaShield.Enabled = false;
            int enemyId = Enemy(e => { e.X = 2f; e.Y = 0f; e.Health = 100f; e.MaxHealth = 100f; e.GoldReward = 7; });
            var registry = CreateRegistry(events);
            registry.Skill!.SetTurn(0);
            var scheduler = new FrameScheduler(Store, Config, events);
            registry.AssignToGroups(scheduler);
            scheduler.Phase = GameState.BuildPhase;
            // Bug 回归：composition seal 后不得靠清空 Group 槽绕过生产节点；显式冻结资源输入。
            Store.PlayerMaxMana[0] = 100f;
            Store.PlayerMana[0] = 100f;
            Store.PlayerManaRegen[0] = 0f;
            float manaBefore = Store.PlayerMana[0];
            int resolverEventsBefore = Store.DamageResolver.Events.Count;
            registry.Skill.CastSkill(Config.Skills[0].Name);
            Assert.Equal(0, registry.Skill.PendingSkillDamageCount);
            Assert.Equal(1, registry.Skill.RejectedAbilityCount);
            Assert.Equal(SkillDamageRejectReason.PhaseNotAllowed, registry.Skill.LastRejectReason);
            Assert.Equal(manaBefore, Store.PlayerMana[0]);
            scheduler.Tick(1f, 0);

            Assert.Equal(0, registry.Skill.PendingSkillDamageCount);
            Assert.Equal(0, registry.Skill.RejectedSkillDamageCount);
            Assert.Equal(0, registry.Skill.ConsumedSkillDamageCount);
            Assert.Equal(SkillDamageRejectReason.PhaseNotAllowed, registry.Skill.LastRejectReason);
            Assert.Equal(manaBefore, Store.PlayerMana[0]);
            Assert.Equal(0f, Store.GetAbility(0, 0).CurrentCooldown);
            Assert.Equal(100f, Store.EnemyHealth[enemyId]);
            Assert.Equal(0, Store.TotalKills);
            Assert.Equal(0f, Store.GetPlayerGold(0));
            Assert.Equal(0, Store.DamageResolver.PendingRequestCount);
            Assert.Equal(resolverEventsBefore, Store.DamageResolver.Events.Count);
            Assert.Empty(events.Events);
            Assert.True(Renderer.HasLogContaining("ABILITY_REJECTED"));
            Assert.False(Renderer.HasLogContaining("[DEATH]"));
            Assert.False(Renderer.HasLogContaining("[DAMAGE]"));

            scheduler.Phase = GameState.WavePhase;
            registry.Skill.CastSkill(Config.Skills[0].Name);
            Assert.Equal(1, registry.Skill.PendingSkillDamageCount);
            scheduler.Phase = GameState.BuildPhase;
            scheduler.Tick(1f, 1);
            Assert.Equal(0, registry.Skill.PendingSkillDamageCount);
            Assert.Equal(1, registry.Skill.RejectedSkillDamageCount);
            Assert.Equal(SkillDamageRejectReason.PhaseNotAllowed, registry.Skill.LastRejectReason);

            scheduler.Phase = GameState.WavePhase;
            scheduler.Tick(1f, 1);
            Assert.Equal(100f, Store.EnemyHealth[enemyId]);
            Assert.Equal(0, Store.TotalKills);
            Assert.Equal(0, Store.DamageResolver.PendingRequestCount);
            registry.Skill.RejectPendingSkillDamage();
            Assert.Equal(SkillDamageRejectReason.PhaseNotAllowed, registry.Skill.LastRejectReason);
        }

        [Fact]
        public void PhaseContextMatrix_AllNonWaveContextsRejectCombat()
        {
            // Bug 回归：只有 WavePhase 允许 combat，过渡/终态不得由布尔推断放行。
            int playerId = Player();
            ConfigureDamageSkill();
            var registry = CreateRegistry(new RecordingEventBus());
            registry.Skill!.SetTurn(0);
            Enemy(e => { e.X = 1f; e.Y = 0f; e.Health = 100f; e.MaxHealth = 100f; });
            var scheduler = new FrameScheduler(Store, Config);
            registry.AssignToGroups(scheduler);
            GameState[] rejected =
            {
                GameState.Init, GameState.BuildPhase, GameState.Intermission,
                GameState.BranchSelection, GameState.LevelComplete,
                GameState.GameOver, GameState.Victory
            };
            foreach (GameState phase in rejected)
            {
                scheduler.Phase = phase;
                bool cast = registry.Skill.CastSkill(Config.Skills[0].Name);
                Assert.False(cast);
                Assert.Equal(0, registry.Skill.PendingSkillDamageCount);
            }
            scheduler.Phase = GameState.WavePhase;
            var ready = Store.GetAbility(playerId, 0);
            ready.CurrentCooldown = 0f;
            Store.SetAbility(playerId, 0, ready);
            Assert.True(registry.Skill.CastSkill(Config.Skills[0].Name));
            Assert.Equal(rejected.Length, registry.Skill.RejectedAbilityCount);
        }

        [Fact]
        public void StateMachineBindingSynchronizesEveryProductionState()
        {
            // Bug 回归：生产状态机的每个状态都必须同步到所有能力系统。
            var scheduler = new FrameScheduler(Store, Config);
            var stateMachine = new StateMachine();
            Player();
            var registry = new SystemRegistry();
            registry.CreateAll(Store, Config, Renderer, 0, stateMachine, new RecordingEventBus());
            registry.WireDependencies(Store, 0);
            registry.AssignToGroups(scheduler);
            scheduler.BindStateMachine(stateMachine);
            Assert.Equal(GameState.Init, scheduler.Phase);
            AssertSystemsUse(PhaseContextKind.Init);
            Assert.True(stateMachine.TransitionTo(GameState.BuildPhase));
            Assert.Equal(GameState.BuildPhase, scheduler.Phase);
            AssertSystemsUse(PhaseContextKind.Build);
            Assert.True(stateMachine.TransitionTo(GameState.WavePhase));
            Assert.Equal(GameState.WavePhase, scheduler.Phase);
            AssertSystemsUse(PhaseContextKind.Wave);
            Assert.True(stateMachine.TransitionTo(GameState.Intermission));
            Assert.Equal(GameState.Intermission, scheduler.Phase);
            AssertSystemsUse(PhaseContextKind.Intermission);
            Assert.True(stateMachine.TransitionTo(GameState.BranchSelection));
            Assert.Equal(GameState.BranchSelection, scheduler.Phase);
            AssertSystemsUse(PhaseContextKind.BranchSelection);
            Assert.True(stateMachine.TransitionTo(GameState.WavePhase));
            Assert.True(stateMachine.TransitionTo(GameState.LevelComplete));
            Assert.Equal(GameState.LevelComplete, scheduler.Phase);
            AssertSystemsUse(PhaseContextKind.LevelComplete);
            Assert.True(stateMachine.TransitionTo(GameState.BuildPhase));
            Assert.True(stateMachine.TransitionTo(GameState.Victory));
            Assert.Equal(GameState.Victory, scheduler.Phase);
            AssertSystemsUse(PhaseContextKind.Victory);
            Assert.True(stateMachine.TransitionTo(GameState.GameOver));
            Assert.Equal(GameState.GameOver, scheduler.Phase);
            AssertSystemsUse(PhaseContextKind.GameOver);

            void AssertSystemsUse(PhaseContextKind expected)
            {
                Assert.Equal(expected, registry.Skill!.CurrentPhaseContext);
                Assert.Equal(expected, registry.GlobalSkill!.CurrentPhaseContext);
                Assert.Equal(expected, registry.HeroSkill!.CurrentPhaseContext);
                Assert.Equal(expected, registry.TowerActiveSkill!.CurrentPhaseContext);
            }
        }

        private void ConfigureDamageSkill()
        {
            Config.Skills[0].AutoCast = false;
            Config.Skills[0].DamageMultiplier = 1f;
            Config.Skills[0].AreaShape = "circle";
            Config.Skills[0].AreaRadius = 10;
            Config.Skills[0].Cooldown = 0f;
            Config.Skills[0].ManaCost = 10f;
        }

        private int CountDamageFacts(int targetId)
        {
            int count = 0;
            for (int i = 0; i < Store.DamageResolver.Events.Count; i++)
            {
                GameplayEventType type = Store.DamageResolver.Events.Get(i).Type;
                if ((type == GameplayEventType.HitConfirmed || type == GameplayEventType.DamageApplied) &&
                    Store.DamageResolver.Events.Get(i).Target.Index == targetId)
                    count++;
            }
            return count;
        }

        private SystemRegistry CreateRegistry(IBattleEventBus events)
        {
            var registry = new SystemRegistry();
            registry.CreateAll(Store, Config, Renderer, 0, new StateMachine(), events);
            registry.WireDependencies(Store, 0);
            registry.Skill!.InitializePlayerSkills();
            return registry;
        }

        private sealed class RecordingEventBus : IBattleEventBus
        {
            public List<string> Events { get; } = new List<string>();
            public void OnEntityCreated(int entityId, float x, float y, string entityType) => Events.Add("created");
            public void OnTowerCreated(int entityId, float x, float y, TowerType towerType) { }
            public void OnEntityDestroyed(int entityId) => Events.Add("destroyed");
            public void OnPositionChanged(int entityId, float x, float y) { }
            public void OnPositionsChanged(List<(int entityId, float x, float y)> changes) { }
            public void OnDamageDealt(int targetId, float amount, string damageType, bool isCritical) => Events.Add("damage");
            public void OnEntityKilled(int entityId, int killerId) => Events.Add("killed");
            public void OnProjectileFired(float fromX, float fromY, float toX, float toY, float speed) { }
            public void OnWaveStarted(int waveNumber) => Events.Add("wave");
            public void OnGameOver(bool victory) => Events.Add("gameover");
        }
    }
}
