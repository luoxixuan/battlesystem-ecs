using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    public sealed class FrameGraphCombatBehaviorTests : BattleTestBase
    {
        [Fact]
        public void ManyTowersSameEnemyCommitArmorShredAndInvulnerabilityDeterministically()
        {
            // Bug 回归：并行塔不能直接对同一敌人的 shred 做 += 或提前写入本次命中的 I-frame。
            (float health,float shred,float duration,int invuln)? expected=null;
            for(int run=0;run<12;run++)
            {
                using var world=new TestWorld();
                int playerId=world.Player();
                world.DisablePerTypeTowerCapsInstance(playerId);
                int enemy=world.Enemy(e=>e.Health=1000f);
                world.Store.PositionX[enemy]=0f;
                world.Store.PositionY[enemy]=1f;
                world.Store.EnemyInvulnOnHitFrames[enemy]=3;
                var config=new TechTreeConfig
                {
                    branches=new List<TechBranchDef>
                    {
                        new TechBranchDef
                        {
                            id="attack",name="attack",color="red",
                            nodes=new List<TechNodeDef>
                            {
                                new TechNodeDef{id="shred",name="shred",description="shred",cost=0,
                                    prerequisites=new List<string>(),effects=new List<TechEffect>{new TechEffect{type="armor_shred",value=1f}}}
                            }
                        }
                    }
                };
                var tech=new TechTreeSystem(world.Store,world.Renderer,playerId,config,world.Config);
                Assert.True(tech.TryUnlock("shred"));
                for(int i=0;i<16;i++)
                {
                    int tower=world.RawTower(0,0,TowerType.Basic,10f,10,10f);
                    world.Store.TowerArmorShredBonus[tower]=1f;
                }
                world.Store.RebuildSpatialGrid();
                var attack=new TowerAttackSystem(world.Store,world.Renderer,tech);
                attack.SetTurn(0);
                attack.Update(1f);
                var actual=(world.Store.EnemyHealth[enemy],world.Store.EnemyArmorShredStacks[enemy],
                    world.Store.EnemyArmorShredDuration[enemy],world.Store.EnemyInvulnFramesLeft[enemy]);
                expected??=actual;
                Assert.Equal(expected.Value,actual);
                Assert.Equal(840f,actual.Item1,3);
                Assert.Equal(16f,actual.Item2);
                Assert.Equal(4f,actual.Item3);
                Assert.Equal(3,actual.Item4);
            }
        }

        [Fact]
        public void EnemyAbilityTelegraphRunsThroughProductionGraphAndPublishesDamageOnce()
        {
            // Bug 回归：EnemyAbility 创建的预警区必须由生产 graph 的 Telegraph 节点结算一次。
            // typed Activate 只入队；预警带在 ability.commit（Spatial 之后）才创建，当帧不倒计时。
            Config.StrictCatalogReferences = true;
            Config.EnemyAbilities=new List<EnemyAbilityDef>
            {
                new EnemyAbilityDef
                {
                    Id="graph_telegraph",Name="graph_telegraph",AbilityType="aoe_damage",
                    AoeRadius=20,DamageMultiplier=2f,TelegraphDuration=1f,Cooldown=5f
                }
            };
            Config.CompiledCatalog = CatalogCompiler.CompileEnemyExtensions(CatalogCompiler.CreateEmpty(), Config.EnemyAbilities);
            Config.ManaShield.Enabled = false;
            int playerId=Player(p=>{p.Health=100f;p.X=0f;p.Y=0f;});
            int enemyId=Enemy(e=>{e.X=0f;e.Y=10f;e.Damage=10f;});
            var registry=new SystemRegistry();
            registry.CreateAll(Store,Config,Renderer,playerId,new StateMachine());
            registry.WireDependencies(Store,playerId);
            int published=0;
            float publishedDamage=0f;
            float publishedRemaining=0f;
            registry.EventBus!.PlayerDamaged.Subscribe(evt=>{published++;publishedDamage+=evt.Damage;publishedRemaining=evt.RemainingHealth;});
            var scheduler=new FrameScheduler(Store,Config);
            registry.AssignToGroups(scheduler);
            scheduler.Phase=GameState.WavePhase;
            scheduler.Combat.ManaShield = null;
            Store.PlayerManaShield[playerId] = 0f;
            Store.PlayerManaShieldCap[playerId] = 0f;
            Store.PlayerManaShieldAbsorbRatio[playerId] = 0f;
            registry.EnemyAbility!.EnqueueAbility(enemyId,"graph_telegraph");

            scheduler.Tick(1f,0);
            Assert.Equal(0,published);
            Assert.Equal(100f,Store.PlayerCurrentHealth[playerId],3);
            Assert.Equal(1,registry.Telegraph!.ActiveZoneCount);

            scheduler.Tick(1f,1);

            Assert.Equal(1,published);
            Assert.Equal(100f-Store.PlayerCurrentHealth[playerId],publishedDamage,3);
            Assert.True(Store.PlayerCurrentHealth[playerId]<100f);
            Assert.Equal(publishedRemaining,Store.PlayerCurrentHealth[playerId],3);
            Assert.Equal(0,registry.Telegraph!.ActiveZoneCount);
            FrameNodeAdapter telegraph=Assert.Single(scheduler.FrameGraphPlan,
                node=>node.Metadata.Id.Value=="spatial.telegraph.update");
            Assert.Contains(FrameResource.TelegraphState,telegraph.Metadata.Writes);
            Assert.Contains(FrameResource.PlayerResources,telegraph.Metadata.Writes);
            Assert.Contains(FrameResource.GameplayEvents,telegraph.Metadata.Writes);
        }

    }
}
