using System;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>
    /// 第 5 轮语义取舍（luo 已批准）的钉住测试：
    /// 塔目标缓存（Round 5a）与敌人 AI 决策降频（Round 5b）。
    /// 两者都改变可观测行为，所以测试直接断言新行为，而不是只测“没坏”。
    /// </summary>
    public sealed class TargetCacheAndAiCadenceTests : BattleTestBase
    {
        // ── 塔目标缓存（Round 5a）─────────────────────────────────────────

        [Fact]
        public void TargetCache_ReusesTargetUntilRefreshFrame()
        {
            var (attack, _, near, far) = SetupTwoEnemyTower();

            TickTowerFrame(attack, 1);
            Assert.Equal(990f, Store.EnemyHealth[near], 3);
            Assert.Equal(1000f, Store.EnemyHealth[far], 3);

            // 更优目标出现：移到比 near 更近的位置，但缓存期内塔不切换。
            Store.PositionX[far] = 5f;
            Store.PositionY[far] = 5.5f;

            // 第 2–7 帧复用缓存（刷新间隔 8 帧）：塔继续打 near。
            for (int frame = 2; frame <= 7; frame++)
            {
                TickTowerFrame(attack, frame);
                Assert.Equal(1000f - 10f * frame, Store.EnemyHealth[near], 3);
                Assert.Equal(1000f, Store.EnemyHealth[far], 3);
            }

            // 第 8 帧是该塔的刷新帧（(8 + 0) % 8 == 0）：重扫后切到更近的 far。
            TickTowerFrame(attack, 8);
            Assert.Equal(930f, Store.EnemyHealth[near], 3);
            Assert.Equal(990f, Store.EnemyHealth[far], 3);
        }

        [Fact]
        public void TargetCache_InvalidTargetRetargetsImmediately()
        {
            var (attack, _, near, far) = SetupTwoEnemyTower();

            TickTowerFrame(attack, 1);
            Assert.Equal(990f, Store.EnemyHealth[near], 3);

            // 缓存目标移出射程：不等刷新帧，下一发立即重选 far。
            Store.PositionX[near] = 5f;
            Store.PositionY[near] = 50f;

            TickTowerFrame(attack, 2);
            Assert.Equal(990f, Store.EnemyHealth[near], 3);
            Assert.Equal(990f, Store.EnemyHealth[far], 3);
        }

        [Fact]
        public void TargetCache_NoTargetStaysCachedUntilRefreshFrame()
        {
            Player(p => { p.Health = 100f; });
            int tower = RawTower(5, 5, TowerType.Basic, 10f, 3, 1f, 1, 50f);
            Store.TowerTargetingMode[tower] = TowerTargetingMode.Nearest;
            Store.TowerCritChance[tower] = 0f;
            Store.TowerDamageVariance[tower] = 0f;
            var attack = new TowerAttackSystem(Store, Renderer, null);

            // 第 1 帧射程内无敌人，缓存“无目标”。
            TickTowerFrame(attack, 1);

            int enemy = Enemy(e => { e.X = 5f; e.Y = 6f; e.Health = 1000f; e.MaxHealth = 1000f; });

            // 刷新帧之前不重扫：敌人进场后仍不被打。
            for (int frame = 2; frame <= 7; frame++)
            {
                TickTowerFrame(attack, frame);
                Assert.Equal(1000f, Store.EnemyHealth[enemy], 3);
            }

            // 第 8 帧刷新：重扫后命中。
            TickTowerFrame(attack, 8);
            Assert.Equal(990f, Store.EnemyHealth[enemy], 3);
        }

        [Fact]
        public void TargetCache_SameFrameRepeatedUpdateStillRescans()
        {
            var (attack, _, near, far) = SetupTwoEnemyTower();

            TickTowerFrame(attack, 1);
            Assert.Equal(990f, Store.EnemyHealth[near], 3);

            // 同一帧内再次调用 Update（帧号未推进）：缓存不生效，立即重扫。
            Store.PositionX[far] = 5f;
            Store.PositionY[far] = 5.5f;
            Store.RebuildSpatialGrid();
            attack.SetTurn(1);
            attack.Update(1f);
            Store.ResolveEnemiesKilledThisFrame();
            Assert.Equal(990f, Store.EnemyHealth[near], 3);
            Assert.Equal(990f, Store.EnemyHealth[far], 3);
        }

        // ── AI 决策降频（Round 5b）────────────────────────────────────────

        [Fact]
        public void AiCadence_ActionChangesOnlyOnTickFrames()
        {
            var ai = CreateAi();
            int eid = Store.AddEnemy(3f, 3f, 1f, 100f, 100f, 5f, 10, 1, "E");
            Store.EnemyBehaviorTree[eid] = ActionTree("move_to_target", EnemyActionType.MoveToTarget);

            TickAiFrame(ai, 1); // 首调必求值
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(eid));

            Store.EnemyBehaviorTree[eid] = ActionTree("retreat", EnemyActionType.Retreat);
            TickAiFrame(ai, 2); // 非决策帧：换树也不改动作
            Assert.Equal(EnemyActionType.MoveToTarget, Store.GetEnemyActionEnum(eid));
            TickAiFrame(ai, 3); // 决策帧（3 % 3 == 0）：动作跟上
            Assert.Equal(EnemyActionType.Retreat, Store.GetEnemyActionEnum(eid));

            Store.EnemyBehaviorTree[eid] = ActionTree("dodge", EnemyActionType.Dodge);
            TickAiFrame(ai, 4); // 非决策帧
            Assert.Equal(EnemyActionType.Retreat, Store.GetEnemyActionEnum(eid));
            TickAiFrame(ai, 5); // 非决策帧
            Assert.Equal(EnemyActionType.Retreat, Store.GetEnemyActionEnum(eid));
            TickAiFrame(ai, 6); // 决策帧（6 % 3 == 0）：动作跟上
            Assert.Equal(EnemyActionType.Dodge, Store.GetEnemyActionEnum(eid));
        }

        [Fact]
        public void AiCadence_AttackCooldownStillDecrementsOnOffFrames()
        {
            var ai = CreateAi();
            int eid = Store.AddEnemy(3f, 3f, 1f, 100f, 100f, 5f, 10, 1, "E");
            Store.EnemyBehaviorTree[eid] = ActionTree("move_to_target", EnemyActionType.MoveToTarget);
            Store.EnemyAttackCooldownLeft[eid] = 2.5f;

            TickAiFrame(ai, 1); // 决策帧：2.5 -> 1.5
            Assert.Equal(1.5f, Store.EnemyAttackCooldownLeft[eid], 3);
            TickAiFrame(ai, 2); // 非决策帧：冷却照常递减到 0.5
            Assert.Equal(0.5f, Store.EnemyAttackCooldownLeft[eid], 3);
            TickAiFrame(ai, 3); // 决策帧：0.5 -> 0
            Assert.Equal(0f, Store.EnemyAttackCooldownLeft[eid], 3);
        }

        // ── 共享脚手架 ─────────────────────────────────────────────────────

        private (TowerAttackSystem attack, int tower, int near, int far) SetupTwoEnemyTower()
        {
            Player(p => { p.Health = 100f; });
            int tower = RawTower(5, 5, TowerType.Basic, 10f, 3, 1f, 1, 50f);
            Store.TowerTargetingMode[tower] = TowerTargetingMode.Nearest;
            Store.TowerCritChance[tower] = 0f;
            Store.TowerDamageVariance[tower] = 0f;
            int near = Enemy(e => { e.X = 5f; e.Y = 6f; e.Health = 1000f; e.MaxHealth = 1000f; });
            int far = Enemy(e => { e.X = 5f; e.Y = 8f; e.Health = 1000f; e.MaxHealth = 1000f; });
            var attack = new TowerAttackSystem(Store, Renderer, null);
            return (attack, tower, near, far);
        }

        private void TickTowerFrame(TowerAttackSystem attack, int turn)
        {
            Store.BeginFrame();
            attack.SetTurn(turn);
            Store.RebuildSpatialGrid();
            attack.Update(1f);
            Store.ResolveEnemiesKilledThisFrame();
        }

        private EnemyAISystem CreateAi()
        {
            Player(p => { p.Health = 100f; });
            // 玩家放远处，避免回退路径把敌人判成近战攻击。
            Store.PositionX[0] = 500f;
            Store.PositionY[0] = 500f;
            var ability = new EnemyAbilitySystem(Store, Renderer, 0, Config);
            return new EnemyAISystem(Store, Renderer, 0, Config, ability);
        }

        private void TickAiFrame(EnemyAISystem ai, int turn)
        {
            Store.BeginFrame();
            ai.SetTurn(turn, 1f);
            ai.Update();
            Store.ResolveEnemiesKilledThisFrame();
        }

        private static BTCachedTree ActionTree(string action, EnemyActionType actionEnum)
        {
            var node = new BTCachedNode
            {
                Id = action,
                Type = BTNodeType.Action,
                Action = action,
                PrecomputedActionEnum = actionEnum,
                Children = Array.Empty<int>(),
            };
            return new BTCachedTree
            {
                MonsterType = "Test",
                Root = node,
                Nodes = new[] { node },
            };
        }
    }
}
