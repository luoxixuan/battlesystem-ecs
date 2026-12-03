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
        [InlineData(false)]
        [InlineData(true)]
        public void WarmUnnamedFallbackDecisionsHaveNoPerEnemyAllocation(bool configuredTree)
        {
            // Bug 回归：未命名敌人的缓存命中不应构造默认名字。
            var ai = MakeAi(Player(p => { p.X = 8f; p.Y = 8f; }));
            var enemies = new int[32];
            for (int i = 0; i < enemies.Length; i++)
                enemies[i] = Enemy(e => e.Name = null!);
            const string explicitName = "NamedEnemy";
            if (configuredTree)
            {
                var tree = ActionTree("move_to_target");
                foreach (int enemy in enemies) Config.BehaviorTrees[Store.GetName(enemy)] = tree;
                Config.BehaviorTrees[explicitName] = tree;
            }

            long unnamedBytes = MeasureWarmTicks();
            // 用同样的敌人和帧数扣除 Update 自身的固定分配。
            foreach (int enemy in enemies)
                Store.SetEntityName(enemy, explicitName);
            long namedBytes = MeasureWarmTicks();

            Assert.Equal(namedBytes, unnamedBytes);
            Assert.All(enemies, id => Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(id)));

            long MeasureWarmTicks()
            {
                for (int i = 0; i < 32; i++) Tick(ai, i);
                long before = System.GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 32; i++) Tick(ai, i + 32);
                return System.GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }

        [Fact]
        public void FallbackTreeLookupTracksExplicitNameAndTypeChanges()
        {
            // Bug 回归：无挂载行为树时，缓存必须随名字与类型变化失效。
            var ai = MakeAi(Player(p => { p.X = 8f; p.Y = 8f; }));
            int enemy = Enemy(e => e.Name = null!);
            string defaultName = Store.GetName(enemy);
            Config.BehaviorTrees[defaultName] = ActionTree("none");
            Config.BehaviorTrees["Passive"] = ActionTree("none");
            Config.BehaviorTrees["Moving"] = ActionTree("move_to_target");

            Tick(ai, 1);
            Assert.Equal(EnemyActionType.None, Store.GetEnemyActionEnum(enemy));

            Store.SetEntityName(enemy, "Moving");
            Tick(ai, 2);
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(enemy));

            Store.EnemyTypeName[enemy] = "Passive";
            Tick(ai, 3);
            Assert.Equal(EnemyActionType.None, Store.GetEnemyActionEnum(enemy));

            Store.EnemyTypeName[enemy] = null!;
            Tick(ai, 4);
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(enemy));

            Store.SetEntityName(enemy, "Passive");
            Tick(ai, 5);
            Assert.Equal(EnemyActionType.None, Store.GetEnemyActionEnum(enemy));

            Store.SetEntityName(enemy, null!);
            Tick(ai, 6);
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(enemy));
        }

        [Fact]
        public void RecycledUnnamedSlotResolvesFallbackTreeForNewGeneration()
        {
            // Bug 回归：相同槽位和输入的新实体必须重新查找行为树。
            var ai = MakeAi(Player(p => { p.X = 8f; p.Y = 8f; }));
            int enemy = Enemy(e => e.Name = null!);
            Tick(ai, 1);
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(enemy));

            Config.BehaviorTrees[Store.GetName(enemy)] = ActionTree("none");
            Tick(ai, 2);
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(enemy));

            Store.DestroyEntity(enemy);
            int replacement = Enemy(e => e.Name = null!);
            Assert.Equal(enemy, replacement);
            Tick(ai, 3);
            Assert.Equal(EnemyActionType.None, Store.GetEnemyActionEnum(replacement));
        }

        private static BehaviorTreeDef ActionTree(string action) => new BehaviorTreeDef
        {
            RootId = "root",
            Nodes = new Dictionary<string, BTNodeDef>
            {
                ["root"] = new BTNodeDef { Type = "Action", Action = action }
            }
        };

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

        [Theory]
        [InlineData(2)]
        [InlineData(600)]
        public void PolymorphTicksAndExpiresWhileDecoyOrStunKeepsActionNone(int enemyCount)
        {
            // Bug 回归：替身和眩晕的动作覆盖不能暂停变形计时。
            var ai = MakeAi(Player(p => { p.X = 8f; p.Y = 8f; }));
            int decoy = Enemy();
            int stunned = Enemy();
            for (int i = 2; i < enemyCount; i++) Enemy();
            Tick(ai, 1);

            Store.EnemyIsDecoy[decoy] = true;
            Store.EnemyDecoyLifetimeLeft[decoy] = 10f;
            Store.EnemyStunFlag[stunned] = true;
            int[] targets = { decoy, stunned };
            foreach (int id in targets) Store.ApplyPolymorph(id, 2, 1.5f);

            Tick(ai, 2);
            Assert.All(targets, id =>
            {
                Assert.Equal(EnemyActionType.None, Store.GetEnemyActionEnum(id));
                Assert.Equal(1f, Store.EnemyPolymorphDurationLeft[id]);
                Assert.Equal(1.5f, Store.EnemyPolymorphDamageTakenMultiplier[id]);
            });

            Tick(ai, 3);
            Assert.All(targets, id =>
            {
                Assert.Equal(EnemyActionType.None, Store.GetEnemyActionEnum(id));
                Assert.False(Store.EnemyIsPolymorphed[id]);
                Assert.Equal(0f, Store.EnemyPolymorphDurationLeft[id]);
                Assert.Equal(1f, Store.EnemyPolymorphDamageTakenMultiplier[id]);
            });
            Assert.True(Store.EnemyActive[decoy]);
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
