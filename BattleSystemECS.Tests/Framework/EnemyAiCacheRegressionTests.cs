using System.Collections.Generic;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class EnemyAiCacheRegressionTests : BattleTestBase
    {
        private EnemyAISystem MakeAi(int playerId) =>
            new EnemyAISystem(Store, Renderer, playerId, Config,
                new EnemyAbilitySystem(Store, Renderer, playerId, Config));

        private static void Tick(EnemyAISystem ai, int turn)
        {
            ai.SetTurn(turn, 1f);
            ai.Update();
        }

        private static BTCachedTree ConditionalTree(string condition, string op, float value) =>
            BTCachedTreeBuilder.Build(new BehaviorTreeDef
            {
                RootId = "root",
                Nodes = new Dictionary<string, BTNodeDef>
                {
                    ["root"] = new BTNodeDef { Type = "Selector", Children = new[] { "sequence", "move" } },
                    ["sequence"] = new BTNodeDef { Type = "Sequence", Children = new[] { "condition", "attack" } },
                    ["condition"] = new BTNodeDef { Type = "Condition", Condition = condition, Operator = op, Value = value },
                    ["attack"] = new BTNodeDef { Type = "Action", Action = "attack_melee" },
                    ["move"] = new BTNodeDef { Type = "Action", Action = "move_to_target" }
                }
            });

        [Theory]
        [InlineData(2)]
        [InlineData(600)]
        public void MovingPlayerInvalidatesEachStationaryEnemyDecision(int enemyCount)
        {
            int playerId = Player(p => { p.X = 8f; p.Y = 8f; });
            var ai = MakeAi(playerId);
            var tree = ConditionalTree("target_in_range", "<=", 1.5f);
            var enemies = new int[enemyCount];
            for (int i = 0; i < enemies.Length; i++)
            {
                int id = Enemy(e => { e.X = 2f; e.Y = 2f; e.Damage = 0f; });
                Store.EnemyBehaviorTree[id] = tree;
                enemies[i] = id;
            }

            Tick(ai, 1);
            Assert.All(enemies, id => Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(id)));

            Store.SetPosition(playerId, 2f, 2f);
            Tick(ai, 2);
            Assert.All(enemies, id => Assert.Equal(EnemyActionType.AttackMelee, Store.GetEnemyActionEnum(id)));
        }

        [Fact]
        public void ChangingOnlyMaximumHealthInvalidatesHealthRatioCondition()
        {
            int playerId = Player(p => { p.X = 8f; p.Y = 8f; });
            var ai = MakeAi(playerId);
            int enemy = Enemy(e => { e.X = 2f; e.Y = 2f; e.Health = 100f; e.MaxHealth = 100f; e.Damage = 0f; });
            Store.EnemyBehaviorTree[enemy] = ConditionalTree("health_below", "<", 0.75f);

            Tick(ai, 1);
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(enemy));

            Store.EnemyMaxHealth[enemy] = 200f;
            Tick(ai, 2);
            Assert.Equal(EnemyActionType.AttackMelee, Store.GetEnemyActionEnum(enemy));
        }

        [Theory]
        [InlineData(2)]
        [InlineData(600)]
        public void PolymorphTicksAndExpiresDespiteWarmDecisionCache(int enemyCount)
        {
            int playerId = Player(p => { p.X = 8f; p.Y = 8f; });
            var ai = MakeAi(playerId);
            var tree = ConditionalTree("target_in_range", "<=", 1.5f);
            int target = 0;
            for (int i = 0; i < enemyCount; i++)
            {
                int id = Enemy(e => { e.X = 2f; e.Y = 2f; e.Damage = 0f; });
                Store.EnemyBehaviorTree[id] = tree;
                if (i == 0) target = id;
            }
            Tick(ai, 1);

            Store.ApplyPolymorph(target, 2, 1.5f);
            Tick(ai, 2);
            Assert.Equal(EnemyActionType.Polymorphed, Store.GetEnemyActionEnum(target));
            Assert.Equal(1f, Store.EnemyPolymorphDurationLeft[target]);

            Tick(ai, 3);
            Assert.False(Store.EnemyIsPolymorphed[target]);
            Assert.Equal(1f, Store.EnemyPolymorphDamageTakenMultiplier[target]);
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(target));
        }

        [Fact]
        public void CachedMeleeDecisionStillDealsDamageAfterCooldown()
        {
            int playerId = Player(p => { p.X = 2f; p.Y = 2f; p.Health = 100f; });
            var ai = MakeAi(playerId);
            int enemy = Enemy(e => { e.X = 2f; e.Y = 2f; e.Damage = 5f; });
            Store.EnemyBehaviorTree[enemy] = ConditionalTree("target_in_range", "<=", 1.5f);
            Store.EnemyAttackInterval[enemy] = 2f;

            Tick(ai, 1);
            float afterFirst = Store.GetPlayerCurrentHealth(playerId);
            Assert.True(afterFirst < 100f);

            Tick(ai, 2);
            Assert.Equal(afterFirst, Store.GetPlayerCurrentHealth(playerId));

            Tick(ai, 3);
            Assert.True(Store.GetPlayerCurrentHealth(playerId) < afterFirst);
        }
    }
}
