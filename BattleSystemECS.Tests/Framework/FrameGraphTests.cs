using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class FrameGraphTests : BattleTestBase
    {
        [Fact]
        public void DuplicateNodeFailsWithStableId()
        {
            // Bug 回归：重复 NodeId 必须在 composition 阶段给出稳定诊断。
            var error=Assert.Throws<FrameGraphValidationException>(()=>Build(Node("same"),Node("same")));
            Assert.Contains("same",error.Message,StringComparison.Ordinal);
        }

        [Fact]
        public void CycleFailsWithParticipatingNodes()
        {
            // Bug 回归：cycle 诊断必须列出参与节点，便于定位生产接线。
            var error=Assert.Throws<FrameGraphValidationException>(()=>Build(
                Node("a",after:new[]{(FrameNodeId)"b"}),Node("b",after:new[]{(FrameNodeId)"a"})));
            Assert.Contains("cycle",error.Message,StringComparison.OrdinalIgnoreCase);
            Assert.Contains("a",error.Message,StringComparison.Ordinal);
            Assert.Contains("b",error.Message,StringComparison.Ordinal);
        }

        [Fact]
        public void ProductionTickDispatchesRandomAndWaveCallbacksOnceInCommittedOrder()
        {
            // Bug 回归：同步 delegate 副作用必须由显式 callback 节点按稳定顺序提交。
            Config.RandomEvents=new BattleSystemECS.Config.RandomEventConfig
            {
                GlobalEventChance=1f,
                Events=new List<BattleSystemECS.Config.RandomEventDef>
                {
                    new BattleSystemECS.Config.RandomEventDef
                    {
                        Id="dispatch",Name="dispatch",EventType=BattleSystemECS.Config.RandomEventConfig.Merchant,
                        Weight=1f,Duration=10f,Cooldown=30f
                    }
                }
            };
            int playerId=Player(p=>p.Health=100f);
            var eventBus=new CallbackOrderEventBus();
            var registry=new SystemRegistry();
            registry.CreateAll(Store,Config,Renderer,playerId,new StateMachine(),eventBus);
            registry.WireDependencies(Store,playerId);
            registry.RandomEvent!.OnEventTriggered+=(id,name)=>eventBus.Order.Add("random");
            registry.WaveSpawning!.OnWaveStart+=()=>eventBus.Order.Add("wave-subscriber");
            var scheduler=new FrameScheduler(Store,Config,eventBus);
            registry.AssignToGroups(scheduler);
            scheduler.Phase=GameState.WavePhase;

            scheduler.Tick(0.016f,0);
            scheduler.Tick(0.016f,1);

            Assert.Equal(new[]{"wave-subscriber","wave-presentation","random"},eventBus.Order);
            string[] nodeIds=scheduler.FrameGraphPlan.Select(n=>n.Metadata.Id.Value).ToArray();
            Assert.True(Array.IndexOf(nodeIds,"pregame.random-event.update")<
                Array.IndexOf(nodeIds,"pregame.random-event.callback-dispatch"));
            Assert.True(Array.IndexOf(nodeIds,"spawning.wave.update")<
                Array.IndexOf(nodeIds,"spawning.wave.callback-dispatch"));
        }

        [Fact]
        public void SealedDirectGraphHasZeroSchedulerAllocationAtSteadyState()
        {
            // Bug 回归：封存后的 steady-state Tick 不得产生线程内堆分配。
            Player();
            var scheduler=new FrameScheduler(Store,Config);
            scheduler.Phase=GameState.Intermission;
            scheduler.SealGraphComposition();
            for(int i=0;i<8;i++)scheduler.Tick(0.016f,i);
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<128;i++)scheduler.Tick(0.016f,i+8);
            long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
            Assert.Equal(0,allocated);
        }

        private static float RunEffectClockScenario()
        {
            using var world=new TestWorld();
            int playerId=world.Player();
            int enemyId=world.Enemy(e=>{e.Health=100f;e.MaxHealth=100f;});
            var enemySpec=new Core.GAS.PeriodicSpec(0.25f,new Core.GAS.ExecutionId(8101),Core.GAS.EffectPayloadKind.Damage,
                Core.GAS.MagnitudeSource.Constant,Core.GAS.FirstTickPolicy.NextInterval,Core.GAS.CatchUpPolicy.CatchUpAll,magnitude:1f);
            var combatSpec=new Core.GAS.PeriodicSpec(0.25f,new Core.GAS.ExecutionId(8102),Core.GAS.EffectPayloadKind.Damage,
                Core.GAS.MagnitudeSource.Constant,Core.GAS.FirstTickPolicy.NextInterval,Core.GAS.CatchUpPolicy.CatchUpAll,magnitude:1f);
            var enemyEffect=new Core.GAS.GameplayEffectDefinition(new Core.GAS.EffectId(8101),Core.GAS.EffectType.Periodic,
                Array.Empty<Core.GAS.ModifierDefinition>(),2f,Core.GAS.ClockId.Enemy,Core.GAS.StackingBehavior.None,1,
                Core.GAS.RefreshPolicy.None,Core.GAS.SourceDeathPolicy.Persist,Core.GAS.EffectPayloadKind.Damage,
                default(Core.GAS.TagId),enemySpec,Array.Empty<Core.GAS.ExecutionId>());
            var combatEffect=new Core.GAS.GameplayEffectDefinition(new Core.GAS.EffectId(8102),Core.GAS.EffectType.Periodic,
                Array.Empty<Core.GAS.ModifierDefinition>(),2f,Core.GAS.ClockId.Combat,Core.GAS.StackingBehavior.None,1,
                Core.GAS.RefreshPolicy.None,Core.GAS.SourceDeathPolicy.Persist,Core.GAS.EffectPayloadKind.Damage,
                default(Core.GAS.TagId),combatSpec,Array.Empty<Core.GAS.ExecutionId>());
            Assert.True(world.Store.GameplayEffectsRuntime.TryApply(enemyEffect.Id,enemyEffect,
                world.Store.GetEntityHandle(playerId),world.Store.GetEntityHandle(enemyId),out _,ownerPlayerId:playerId));
            Assert.True(world.Store.GameplayEffectsRuntime.TryApply(combatEffect.Id,combatEffect,
                world.Store.GetEntityHandle(playerId),world.Store.GetEntityHandle(enemyId),out _,ownerPlayerId:playerId));
            world.Store.PlayerBulletTimeTurnsLeft[playerId]=1f;
            world.Store.PlayerBulletTimeScale[playerId]=0.25f;
            var scheduler=new FrameScheduler(world.Store,world.Config,null,Core.GAS.ClockId.Enemy);
            scheduler.SealGraphComposition();
            scheduler.Tick(1f,0);
            Assert.Equal(Core.GAS.ClockId.Enemy,scheduler.EffectClock);
            Assert.Equal(Core.GAS.ClockId.Enemy,scheduler.LastTimeContext.EffectClock);
            Assert.Equal(0.25f,scheduler.LastTimeContext.EffectDelta);
            return world.Store.EnemyHealth[enemyId];
        }

        private static void AssertCommitNode(FrameScheduler scheduler,string id)
        {
            FrameNodeAdapter node=Assert.Single(scheduler.FrameGraphPlan,n=>n.Metadata.Id.Value==id);
            Assert.Equal(FrameExecutionSemantics.SerialCommit,node.Metadata.ExecutionSemantics);
        }

        private static void AssertPrepareNode(FrameScheduler scheduler,string id)
        {
            FrameNodeAdapter node=Assert.Single(scheduler.FrameGraphPlan,n=>n.Metadata.Id.Value==id);
            Assert.Equal(FrameExecutionSemantics.SerialPrepare,node.Metadata.ExecutionSemantics);
        }

        private static void AssertParallelNode(FrameScheduler scheduler,string id,FrameResource expectedWrite)
        {
            FrameNodeAdapter node=Assert.Single(scheduler.FrameGraphPlan,n=>n.Metadata.Id.Value==id);
            Assert.Equal(FrameExecutionSemantics.InternalParallelCollectSerialCommit,node.Metadata.ExecutionSemantics);
            Assert.Contains(expectedWrite,node.Metadata.Writes);
        }

        private static void AssertDisjointParallelNode(FrameScheduler scheduler,string id,FrameResource expectedWrite)
        {
            FrameNodeAdapter node=Assert.Single(scheduler.FrameGraphPlan,n=>n.Metadata.Id.Value==id);
            Assert.Equal(FrameExecutionSemantics.ParallelDisjointWrite,node.Metadata.ExecutionSemantics);
            Assert.Contains(expectedWrite,node.Metadata.Writes);
        }

        private static void AssertSerialCommitNode(FrameScheduler scheduler,string id)
        {
            FrameNodeAdapter node=Assert.Single(scheduler.FrameGraphPlan,n=>n.Metadata.Id.Value==id);
            Assert.Equal(FrameExecutionSemantics.SerialCommit,node.Metadata.ExecutionSemantics);
        }

        private static void AssertProfileResources(FrameScheduler scheduler,string id,FrameResource[] reads,FrameResource[] writes)
        {
            FrameNodeAdapter node=Assert.Single(scheduler.FrameGraphPlan,n=>n.Metadata.Id.Value==id);
            Assert.Equal(reads,node.Metadata.Reads);
            Assert.Equal(writes,node.Metadata.Writes);
        }

        private static FrameNodeMetadata CloneMetadata(FrameNodeMetadata source,FrameBindingId bindingId,
            FrameAccessReviewRecord review)
        {
            return new FrameNodeMetadata(source.Id,source.ActivePhases,source.TimeDomain,source.ExecutionSemantics,
                source.Reads,source.Writes,source.Before,source.After,source.RequiredDependencies,source.OptionalDependencies,
                bindingId,source.AccessProfile.Owner,source.AccessProfile.Evidence,review.Id,review,
                source.AccessProfile.RequiresSystemBinding);
        }

        private static FrameGraph Build(params FrameNodeAdapter[] nodes)
        {
            var builder=new FrameGraphBuilder();
            for(int i=0;i<nodes.Length;i++)builder.Add(nodes[i]);
            return builder.BuildAndSeal();
        }

        private static FrameGraph BuildMetadataVariant(string binding,string review,string required,
            OptionalDependencyPolicy policy,bool optionalAvailable,FrameGraphCompositionKind compositionKind)
        {
            var metadata=new FrameNodeMetadata("profile",FramePhaseMask.Wave,FrameTimeDomain.None,
                FrameExecutionSemantics.SerialUpdate,requiredDependencies:new[]{required},
                optionalDependencies:new[]{new OptionalFrameDependency("Optional",policy)},bindingId:binding,
                owner:"owner",evidence:FrameAccessEvidence.SourceReviewed,reviewId:review,requiresSystemBinding:true);
            var builder=new FrameGraphBuilder(compositionKind).AddAvailableDependency(required);
            if(optionalAvailable)builder.AddAvailableDependency("Optional");
            return builder.Add(new FrameNodeAdapter(metadata,new DelegateSystem(c=>{}))).BuildAndSeal();
        }

        private static FrameNodeAdapter Node(string id,FramePhaseMask phases=FramePhaseMask.Wave,
            FrameTimeDomain domain=FrameTimeDomain.None,IReadOnlyList<FrameResource>? reads=null,
            IReadOnlyList<FrameResource>? writes=null,IReadOnlyList<FrameNodeId>? before=null,IReadOnlyList<FrameNodeId>? after=null,
            IReadOnlyList<string>? required=null,OptionalFrameDependency? optional=null,
            Action<NodeExecutionContext>? execute=null)
        {
            IReadOnlyList<OptionalFrameDependency> optionalList=optional.HasValue?new[]{optional.Value}:Array.Empty<OptionalFrameDependency>();
            var metadata=new FrameNodeMetadata(id,phases,domain,FrameExecutionSemantics.SerialUpdate,
                reads,writes,before:before,after:after,requiredDependencies:required,optionalDependencies:optionalList);
            return new FrameNodeAdapter(metadata,new DelegateSystem(execute??(c=>{})));
        }

        private sealed class CallbackOrderEventBus : IBattleEventBus
        {
            public List<string> Order { get; }=new List<string>();
            public void OnEntityCreated(int entityId,float x,float y,string entityType) { }
            public void OnTowerCreated(int entityId,float x,float y,TowerType towerType) { }
            public void OnEntityDestroyed(int entityId) { }
            public void OnPositionChanged(int entityId,float x,float y) { }
            public void OnPositionsChanged(List<(int entityId,float x,float y)> changes) { }
            public void OnDamageDealt(int targetId,float amount,string damageType,bool isCritical) { }
            public void OnEntityKilled(int entityId,int killerId) { }
            public void OnProjectileFired(float fromX,float fromY,float toX,float toY,float speed) { }
            public void OnWaveStarted(int waveNumber)=>Order.Add("wave-presentation");
            public void OnGameOver(bool victory) { }
        }
    }
}
