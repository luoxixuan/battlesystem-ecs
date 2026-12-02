using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BattleSystemECS.Config;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Integration
{
    public sealed class FrameGraphProductionFlowTests : BattleTestBase
    {
        [Fact]
        public void ReflectRequestRunsThroughProductionDeathCallbacksRewardAndEventsOnce()
        {
            // Bug 回归：原始反伤必须经生产 graph 的提交与拆分死亡回调精确结算一次。
            var events=new RecordingBattleEventBus();
            int playerId=Player();
            int towerId=Tower(0,0);
            int enemyId=Enemy(e=>{e.Health=5f;e.MaxHealth=5f;e.GoldReward=7;});
            Store.TowerReflectRatio[towerId]=1f;
            var registry=new SystemRegistry();
            registry.CreateAll(Store,Config,Renderer,playerId,new StateMachine(),events);
            registry.WireDependencies(Store,playerId);
            var scheduler=new FrameScheduler(Store,Config,events);
            registry.AssignToGroups(scheduler);
            scheduler.Phase=GameState.WavePhase;
            float comboBefore=Store.PlayerComboCount[playerId];
            registry.ReflectTower!.QueueReflect(towerId,enemyId,10f);

            scheduler.Tick(0.016f,0);

            Assert.False(Store.EnemyActive[enemyId]);
            Assert.Equal(1,Store.TotalKills);
            Assert.Equal(7f,Store.GetPlayerGold(playerId));
            Assert.Equal(comboBefore+1f,Store.PlayerComboCount[playerId]);
            Assert.Equal(new[]{"killed","destroyed"},events.KillEvents);
            string[] ordered={"combat.reflect.resolve","combat.reflect.apply","damage.commit",
                "primary-death.resolve","primary-death.callback-dispatch"};
            int[] indices=ordered.Select(id=>scheduler.FrameGraphPlan.ToList()
                .FindIndex(node=>node.Metadata.Id.Value==id)).ToArray();
            Assert.All(indices,index=>Assert.True(index>=0));
            Assert.Equal(indices.OrderBy(index=>index),indices);
        }

        [Fact]
        public void BulletTimeDoesNotScaleTurnBasedAiTimers()
        {
            // Bug 回归：bullet-time 只缩放 EnemyDelta，不得改变按 Tick 计数的 burrow/channel 持续回合数。
            Config.EnemyAbilities=new List<EnemyAbilityDef>{new EnemyAbilityDef
            {Id="turn-cast",Name="turn-cast",AbilityType="self_heal",CastTime=2f,HealAmount=0f}};
            int playerId=Player(p=>p.Health=10000f);
            var runtime=Systems.BenchmarkCompositionFactory.Create(Store,Config,Renderer,playerId,
                scenarioKind:FrameScenarioKind.FixedPopulationBenchmark);
            int enemyId=Enemy(e=>{e.Health=100f;e.MaxHealth=100f;});
            runtime.Registry.EnemyBurrow!.TriggerBurrow(enemyId,2f,0f,0f,0f);
            runtime.Registry.EnemyAbility!.EnqueueAbility(enemyId,"turn-cast");
            Store.ActivateBulletTime(playerId,2f,0.1f);
            runtime.StateMachine.TransitionTo(GameState.BuildPhase);
            runtime.StateMachine.TransitionTo(GameState.WavePhase);

            runtime.Scheduler.Tick(0.016f,1);

            Assert.Equal(0.0016f,runtime.Scheduler.LastTimeContext.EnemyDelta,5);
            Assert.Equal(1f,Store.EnemyBurrowTimer[enemyId]);
            Assert.Equal(1f,Store.EnemyChannelTimer[enemyId]);
            FrameNodeAdapter burrow=Assert.Single(runtime.Scheduler.FrameGraphPlan,
                n=>n.Metadata.Id.Value=="ai.burrow.update");
            FrameNodeAdapter channel=Assert.Single(runtime.Scheduler.FrameGraphPlan,
                n=>n.Metadata.Id.Value=="ai.enemy-ability.cast-timers");
            Assert.Equal(FrameTimeDomain.None,burrow.Metadata.TimeDomain);
            Assert.Equal(FrameTimeDomain.None,channel.Metadata.TimeDomain);
        }

        private sealed class RecordingBattleEventBus : IBattleEventBus
        {
            public List<string> KillEvents { get; }=new List<string>();
            public List<int> WaveStarts { get; }=new List<int>();
            public void OnEntityCreated(int entityId,float x,float y,string entityType) { }
            public void OnTowerCreated(int entityId,float x,float y,TowerType towerType) { }
            public void OnEntityDestroyed(int entityId)=>KillEvents.Add("destroyed");
            public void OnPositionChanged(int entityId,float x,float y) { }
            public void OnPositionsChanged(List<(int entityId,float x,float y)> changes) { }
            public void OnDamageDealt(int targetId,float amount,string damageType,bool isCritical) { }
            public void OnEntityKilled(int entityId,int killerId)=>KillEvents.Add("killed");
            public void OnProjectileFired(float fromX,float fromY,float toX,float toY,float speed) { }
            public void OnWaveStarted(int waveNumber)=>WaveStarts.Add(waveNumber);
            public void OnGameOver(bool victory) { }
        }
    }
}
