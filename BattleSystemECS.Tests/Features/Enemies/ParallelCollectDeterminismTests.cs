using System;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Features.Enemies
{
    public sealed class ParallelCollectDeterminismTests : BattleTestBase
    {
        [Theory]
        [InlineData(8)]
        [InlineData(600)]
        public void EnemyAiDecoyExpiryQueuesStableDeathsExactlyOnce(int enemyCount)
        {
            int playerId=Player();
            int callbackCount=0;
            Store.OnEnemyKilled+=(enemyId,killerId)=>callbackCount++;
            for(int i=0;i<enemyCount;i++)
            {
                int enemyId=Enemy(e=>{e.Health=1f;e.MaxHealth=1f;e.GoldReward=0;});
                Store.EnemyIsDecoy[enemyId]=true;
                Store.EnemyDecoyLifetimeLeft[enemyId]=0.001f;
            }
            var ability=new EnemyAbilitySystem(Store,Renderer,playerId,Config);
            var system=new EnemyAISystem(Store,Renderer,playerId,Config,ability);

            system.SetTurn(1,0.016f);
            system.Update();
            Store.ResolveEnemiesKilledThisFrame();
            Store.ResolveEnemiesKilledThisFrame();

            Assert.Equal(0,Store.GetActiveEnemyCount());
            Assert.Equal(enemyCount,callbackCount);
            Assert.Equal(enemyCount,Store.TotalKills);
            Assert.Equal(0f,Store.GetPlayerGold(playerId));
        }

        [Fact]
        public void EnemyAiParallelAttackAndLifestealCommitInStableEnemyOrder()
        {
            // Bug 回归：并行 AI collect 后必须串行写玩家 HP，并按稳定敌人顺序应用吸血。
            int playerId=Player(p=>{p.Health=100000f;p.X=0f;p.Y=0f;});
            const int enemyCount=600;
            var enemies=new int[enemyCount];
            for(int i=0;i<enemyCount;i++)
            {
                int enemyId=Enemy(e=>{e.X=0f;e.Y=0f;e.Health=50f;e.MaxHealth=100f;e.Damage=1f;});
                enemies[i]=enemyId;
                Store.EnemyLifestealActive[enemyId]=true;
                Store.EnemyLifestealRatio[enemyId]=0.5f;
                Store.EnemyLifestealCap[enemyId]=1f;
            }
            var ability=new EnemyAbilitySystem(Store,Renderer,playerId,Config);
            var system=new EnemyAISystem(Store,Renderer,playerId,Config,ability);

            system.SetTurn(1,0.016f);
            system.Update();

            Assert.Equal(100000f-enemyCount,Store.PlayerCurrentHealth[playerId]);
            for(int i=0;i<enemies.Length;i++)Assert.Equal(50.5f,Store.EnemyHealth[enemies[i]]);
        }

        [Fact]
        public void BleedAndFrostbitePreparedEventsDrainInEnemyIndexOrder()
        {
            // Bug 回归：DoT tick collect 必须按敌人槽独占写入并在屏障后稳定提交。
            int playerId=Player();
            const int enemyCount=1024;
            var enemies=new int[enemyCount];
            var bleed=new BleedSystem(Store,playerId);
            var frostbite=new FrostbiteSystem(Store,playerId);
            for(int i=0;i<enemyCount;i++)
            {
                int enemyId=Enemy(e=>{e.Health=1000f;e.MaxHealth=1000f;});
                enemies[i]=enemyId;
                Store.EnemyBleedMaxStacks[enemyId]=10f;
                bleed.ApplyBleedFromTower(0,enemyId,1f,0.001f,10f);
                frostbite.ApplyFrostbite(enemyId,0.001f,10f);
            }

            bleed.Update(1f);bleed.ResolveBleedDamage();
            frostbite.Update(1f);frostbite.ResolveFrostbiteDamage();

            for(int i=0;i<enemies.Length;i++)Assert.Equal(998f,Store.EnemyHealth[enemies[i]]);
        }

    }
}
