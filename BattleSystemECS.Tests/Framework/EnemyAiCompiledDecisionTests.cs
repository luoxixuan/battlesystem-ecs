using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Content.Contracts;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class EnemyAiCompiledDecisionTests : BattleTestBase
    {
        [Theory]
        [InlineData("target_in_range", "<=", 2f)]
        [InlineData("target_in_range", "<", 2f)]
        [InlineData("health_below", "!=", 1f)]
        [InlineData("can_attack", ">", 123f)]
        [InlineData("is_charging", "<=", 123f)]
        public void CompiledRulesMatchInterpreterAcrossConditionInputs(string condition, string op, float value)
        {
            int player = Player(p => { p.X = 1f; p.Y = 1f; });
            int enemy = Enemy(e => { e.X = 2f; e.Y = 2f; e.Health = 10f; e.MaxHealth = 10f; });
            var tree = BTCachedTreeBuilder.Build(SimpleTree(condition, op, value, "attack_melee", "move_to_target"));
            Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<BTSimpleProgram>());
            Assert.True(tree.SimpleProgram.HasValue);
            var program = tree.SimpleProgram.GetValueOrDefault();
            var observed = new HashSet<EnemyActionType>();

            foreach (var inputs in new[] { (2f, 10f, 10f, 0), (1f, 4f, 10f, 1), (1f, 4f, float.NaN, 1), (3f, 0f, 0f, 0) })
            {
                Store.SetPosition(enemy, inputs.Item1, inputs.Item1);
                Store.EnemyHealth[enemy] = inputs.Item2;
                Store.EnemyMaxHealth[enemy] = inputs.Item3;
                Store.SetEnemyAIChargeCounter(enemy, inputs.Item4);
                BTCachedTreeEvaluator.EvaluateWithEnumAndAbility(tree, enemy, Store, player, 1,
                    out var expectedAction, out _);
                var actual = program.Evaluate(enemy, Store, player);
                Assert.Equal(expectedAction, actual);
                observed.Add(actual);
            }

            Assert.Equal(2, observed.Count);
        }

        [Theory]
        [InlineData(false, 2)]
        [InlineData(true, 2)]
        [InlineData(false, 600)]
        [InlineData(true, 600)]
        public void AbilityCommitPreservesLiveReentrantOrderAcrossAttachedAndFallbackTrees(bool compile, int enemyCount)
        {
            int player = Player(p => { p.X = 8f; p.Y = 8f; });
            int left = Enemy(e => { e.X = 2f; e.Y = 2f; });
            int right = Enemy(e => { e.X = 2f; e.Y = 2f; e.Name = "CompiledDecisionFallback"; });
            Store.EnemyBehaviorTree[left] = BTCachedTreeBuilder.Build(ActionTree("left-cast"));
            Config.BehaviorTrees["CompiledDecisionFallback"] = ActionTree("right-cast");
            for (int i = 2; i < enemyCount; i++)
                Enemy(e => { e.X = 2f; e.Y = 2f; });
            var seen = new List<(int EnemyId, string AbilityId)>();
            var port = new CallbackPort((id, ability) =>
            {
                seen.Add((id, ability));
                if (id == left)
                {
                    Assert.Equal("right-cast", Store.EnemyCastAbilityId[right]);
                    Store.EnemyCastAbilityId[right] = "reentrant-override";
                }
            });
            var ai = new EnemyAISystem(Store, Renderer, player, Config, port)
            {
                EnableCompiledDecision = compile
            };

            for (int turn = 1; turn <= 2; turn++)
            {
                ai.SetTurn(turn, 1f);
                ai.Update();
            }

            Assert.Equal(new[]
            {
                (left, "left-cast"), (right, "reentrant-override"),
                (left, "left-cast"), (right, "reentrant-override")
            }, seen);
        }

        [Fact]
        public void LeavingSimplePathDoesNotReviveAPreviousFallbackDecision()
        {
            int player = Player(p => { p.X = 8f; p.Y = 8f; });
            const string fallbackType = "CompiledDecisionTransition";
            int enemy = Enemy(e => { e.X = 2f; e.Y = 2f; e.Name = fallbackType; });
            var seen = new List<string>();
            var ai = new EnemyAISystem(Store, Renderer, player, Config, new CallbackPort((_, ability) => seen.Add(ability)));

            ai.SetTurn(1, 1f);
            ai.Update();
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(enemy));

            var attached = BTCachedTreeBuilder.Build(SimpleTree("target_in_range", "<=", 3f, "attack_melee", "move_to_target"));
            Store.EnemyBehaviorTree[enemy] = attached;
            ai.SetTurn(2, 1f);
            ai.Update();
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(enemy));

            Config.BehaviorTrees[fallbackType] = ActionTree("new-fallback");
            Store.EnemyBehaviorTree[enemy] = null!;
            ai.SetTurn(3, 1f);
            ai.Update();

            Assert.Equal(EnemyActionType.AoeDamage, Store.GetEnemyActionEnum(enemy));
            Assert.Equal(new[] { "new-fallback" }, seen);
        }

        [Theory]
        [InlineData("dodge_-1", null)]
        [InlineData("enemy_cast_aoe", "test")]
        public void SimpleShapeWithReferenceOrDodgeMetadataStaysOnInterpreter(string action, string? ability)
        {
            var def = SimpleTree("target_in_range", "<=", 3f, action, "move_to_target");
            def.Nodes["pass"].AbilityId = ability!;
            Assert.Null(BTCachedTreeBuilder.Build(def).SimpleProgram);
        }

        private static BehaviorTreeDef SimpleTree(string condition, string op, float value, string pass, string fail) =>
            new BehaviorTreeDef
            {
                RootId = "root",
                Nodes = new Dictionary<string, BTNodeDef>
                {
                    ["root"] = new BTNodeDef { Type = "Selector", Children = new[] { "check", "fail" } },
                    ["check"] = new BTNodeDef { Type = "Sequence", Children = new[] { "condition", "pass" } },
                    ["condition"] = new BTNodeDef { Type = "Condition", Condition = condition, Operator = op, Value = value },
                    ["pass"] = new BTNodeDef { Type = "Action", Action = pass },
                    ["fail"] = new BTNodeDef { Type = "Action", Action = fail }
                }
            };

        private static BehaviorTreeDef ActionTree(string abilityId) => new BehaviorTreeDef
        {
            RootId = "root",
            Nodes = new Dictionary<string, BTNodeDef>
            {
                ["root"] = new BTNodeDef { Type = "Action", Action = "enemy_cast_aoe", AbilityId = abilityId }
            }
        };

        private sealed class CallbackPort : IEnemyAbilityCommandPort
        {
            private readonly Action<int, string> callback;
            internal CallbackPort(Action<int, string> callback) => this.callback = callback;
            public void EnqueueAbility(int enemyId, string abilityId) => callback(enemyId, abilityId);
        }
    }
}
