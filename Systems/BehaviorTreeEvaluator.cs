using System;
using System.Collections.Generic;
using System.Linq;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Components;

namespace BattleSystemECS.Systems
{
    // ============================================================
    // Cached (array-based) behavior tree types — built once, evaluated O(1) per enemy
    // ============================================================

    public enum BTNodeType { Sequence, Selector, Condition, Action }

    /// <summary>行为树条件种类——构建期由条件字符串一次性映射，避免每帧字符串 switch。</summary>
    public enum BTConditionKind { Unknown = 0, TargetInRange, HealthBelow, CanAttack, IsCharging }

    /// <summary>比较运算符种类——构建期由运算符字符串一次性映射，默认 &lt;=（与旧 Compare 的缺省分支一致）。</summary>
    public enum BTOperatorKind { Lte = 0, Gt, Lt, Gte, Eq, Neq }

    /// <summary>
    /// 行为树输入依赖掩码——构建期由树内全部条件推导：缓存只在树实际读取的输入上失效。
    /// 未知条件 / 未经构建器创建的树一律视为 All（保守，等同旧行为）。
    /// </summary>
    [Flags]
    public enum BTInputMask
    {
        None = 0,
        Position = 1,      // 敌人位置 / 玩家位置（target_in_range、can_attack）
        EnemyHealth = 2,   // 敌人生命比（health_below）
        PlayerHealth = 4,  // 玩家生命（目前没有任何条件读取，保留位以便保守回退）
        Charge = 8,        // 蓄力计数（is_charging）
        AttackReady = 16,  // 攻击就绪（can_attack）
        All = Position | EnemyHealth | PlayerHealth | Charge | AttackReady
    }

    public class BTCachedTree
    {
        public string MonsterType;
        public BTCachedNode Root; // null → use fallback
        public BTCachedNode[] Nodes; // flat array for O(1) index access
        // 构建期推导的输入依赖掩码；InputMaskComputed 为 false（手工构造的树）时调用方必须按 All 处理。
        public BTInputMask InputMask;
        public bool InputMaskComputed;
        internal BTSimpleProgram? SimpleProgram;
    }

    public class BTCachedNode
    {
        public string Id;
        public BTNodeType Type;
        public string Action;       // non-null for Action nodes
        public string Condition;   // non-null for Condition nodes
        public string Operator;
        public float Value;
        public int[] Children;      // indices into BTCachedTree.Nodes
        public EnemyActionType PrecomputedActionEnum; // precomputed at build time; None if not Action
        // Ability ID for enemy_cast_* action nodes
        public string AbilityId;
        // 构建期映射的条件/运算符枚举（与 Condition/Operator 字符串同义；手工构造的节点为 Unknown/Lte）。
        public BTConditionKind ConditionEnum;
        public BTOperatorKind OperatorEnum;
    }

    /// <summary>A reference-free decision for Selector(Sequence(Condition, Action), Action).</summary>
    internal readonly struct BTSimpleProgram
    {
        private readonly BTConditionKind kind;
        private readonly BTOperatorKind op;
        private readonly float value;
        private readonly EnemyActionType whenTrue;
        private readonly EnemyActionType whenFalse;

        private BTSimpleProgram(BTCachedNode condition, EnemyActionType whenTrue, EnemyActionType whenFalse)
        {
            kind = condition.ConditionEnum;
            op = condition.OperatorEnum;
            value = condition.Value;
            this.whenTrue = whenTrue;
            this.whenFalse = whenFalse;
        }

        internal EnemyActionType Evaluate(int enemy, ComponentStore store, int player)
        {
            bool pass;
            switch (kind)
            {
                case BTConditionKind.TargetInRange:
                    pass = BTCachedTreeEvaluator.Compare(Distance(enemy, store, player), value, op);
                    break;
                case BTConditionKind.HealthBelow:
                    float max = store.EnemyMaxHealth[enemy];
                    pass = !(max <= 0f) &&
                        BTCachedTreeEvaluator.Compare(store.EnemyHealth[enemy] / max, value, op);
                    break;
                case BTConditionKind.CanAttack:
                    pass = store.IsEnemyAttackReady(enemy) &&
                        BTCachedTreeEvaluator.Compare(Distance(enemy, store, player), 1.5f, op);
                    break;
                case BTConditionKind.IsCharging:
                    pass = store.GetEnemyAIChargeCounter(enemy) > 0;
                    break;
                default:
                    pass = false;
                    break;
            }
            return pass ? whenTrue : whenFalse;
        }

        private static float Distance(int enemy, ComponentStore store, int player) =>
            Math.Abs(store.PositionX[enemy] - store.PositionX[player]) +
            Math.Abs(store.PositionY[enemy] - store.PositionY[player]);

        // No ability ID or dodge suffix is available in the POD decision. Anything that
        // could need either stays on the original cached interpreter path.
        private static bool IsPlainAction(BTCachedNode node) =>
            node.Type == BTNodeType.Action && !string.IsNullOrEmpty(node.Action) && node.AbilityId == null &&
            (node.PrecomputedActionEnum == EnemyActionType.None ||
             node.PrecomputedActionEnum == EnemyActionType.MoveToTarget ||
             node.PrecomputedActionEnum == EnemyActionType.AttackMelee ||
             node.PrecomputedActionEnum == EnemyActionType.RangedAttack ||
             node.PrecomputedActionEnum == EnemyActionType.ChargeAttack ||
             node.PrecomputedActionEnum == EnemyActionType.Retreat);

        internal static BTSimpleProgram? Compile(BTCachedNode root, BTCachedNode[] nodes)
        {
            if (root == null || root.Type != BTNodeType.Selector || root.Children.Length != 2)
                return null;
            BTCachedNode sequence = nodes[root.Children[0]];
            BTCachedNode fail = nodes[root.Children[1]];
            if (sequence.Type != BTNodeType.Sequence || sequence.Children.Length != 2 || !IsPlainAction(fail))
                return null;
            BTCachedNode condition = nodes[sequence.Children[0]];
            BTCachedNode pass = nodes[sequence.Children[1]];
            if (condition.Type != BTNodeType.Condition || condition.ConditionEnum == BTConditionKind.Unknown ||
                !IsPlainAction(pass))
                return null;
            return new BTSimpleProgram(condition, pass.PrecomputedActionEnum, fail.PrecomputedActionEnum);
        }
    }

    // ============================================================
    // Evaluator — stateless, no dictionary lookups in hot path
    // ============================================================

    public static class BTCachedTreeEvaluator
    {
        /// <summary>
        /// Evaluate behavior tree and return action string (backward-compatible, no out overhead).
        /// </summary>
        public static string Evaluate(
            BTCachedTree bt,
            int enemyId,
            ComponentStore store,
            int playerId,
            int turn)
        {
            var root = bt?.Root;
            if (root == null) return "";
            return EvaluateNode(root, bt, enemyId, store, playerId, turn);
        }

        private static string EvaluateNode(
            BTCachedNode node,
            BTCachedTree bt,
            int enemyId,
            ComponentStore store,
            int playerId,
            int turn)
        {
            switch (node.Type)
            {
                case BTNodeType.Sequence:
                    foreach (int childIdx in node.Children)
                    {
                        var child = bt.Nodes[childIdx];
                        if (child.Type == BTNodeType.Condition &&
                            !EvaluateCondition(child, enemyId, store, playerId))
                            return "";
                        if (child.Type == BTNodeType.Action)
                        {
                            var a = child.Action ?? "";
                            if (!string.IsNullOrEmpty(a)) return a;
                        }
                    }
                    return "";

                case BTNodeType.Selector:
                    foreach (int childIdx in node.Children)
                    {
                        var child = bt.Nodes[childIdx];
                        if (child.Type == BTNodeType.Condition)
                        {
                            if (!EvaluateCondition(child, enemyId, store, playerId))
                                continue;
                        }
                        else if (child.Type == BTNodeType.Action)
                        {
                            var a = child.Action ?? "";
                            if (!string.IsNullOrEmpty(a)) return a;
                        }
                        else if (child.Type == BTNodeType.Sequence)
                        {
                            var result = EvaluateNode(child, bt, enemyId, store, playerId, turn);
                            if (!string.IsNullOrEmpty(result)) return result;
                        }
                    }
                    return "";

                case BTNodeType.Action:
                    return node.Action ?? "";

                default:
                    return "";
            }
        }

        /// <summary>
        /// Evaluate behavior tree and return action string, enum, and ability ID.
        /// Used by EnemyAISystem for enemy_cast_* action nodes.
        /// </summary>
        public static string EvaluateWithEnumAndAbility(
            BTCachedTree bt,
            int enemyId,
            ComponentStore store,
            int playerId,
            int turn,
            out EnemyActionType precomputedEnum,
            out string abilityId)
        {
            abilityId = null;
            var root = bt?.Root;
            if (root == null)
            {
                precomputedEnum = EnemyActionType.None;
                return "";
            }
            return EvaluateNodeWithEnumAndAbility(root, bt, enemyId, store, playerId, turn, out precomputedEnum, out abilityId);
        }

        private static string EvaluateNodeWithEnumAndAbility(
            BTCachedNode node,
            BTCachedTree bt,
            int enemyId,
            ComponentStore store,
            int playerId,
            int turn,
            out EnemyActionType precomputedEnum,
            out string abilityId)
        {
            abilityId = null;
            switch (node.Type)
            {
                case BTNodeType.Sequence:
                    foreach (int childIdx in node.Children)
                    {
                        var child = bt.Nodes[childIdx];
                        if (child.Type == BTNodeType.Condition &&
                            !EvaluateCondition(child, enemyId, store, playerId))
                        {
                            precomputedEnum = EnemyActionType.None;
                            return "";
                        }
                        if (child.Type == BTNodeType.Action)
                        {
                            var a = child.Action ?? "";
                            if (!string.IsNullOrEmpty(a))
                            {
                                precomputedEnum = child.PrecomputedActionEnum;
                                abilityId = child.AbilityId;
                                return a;
                            }
                        }
                    }
                    precomputedEnum = EnemyActionType.None;
                    return "";

                case BTNodeType.Selector:
                    foreach (int childIdx in node.Children)
                    {
                        var child = bt.Nodes[childIdx];
                        if (child.Type == BTNodeType.Condition)
                        {
                            if (!EvaluateCondition(child, enemyId, store, playerId))
                                continue;
                        }
                        else if (child.Type == BTNodeType.Action)
                        {
                            var a = child.Action ?? "";
                            if (!string.IsNullOrEmpty(a))
                            {
                                precomputedEnum = child.PrecomputedActionEnum;
                                abilityId = child.AbilityId;
                                return a;
                            }
                        }
                        else if (child.Type == BTNodeType.Sequence)
                        {
                            var result = EvaluateNodeWithEnumAndAbility(child, bt, enemyId, store, playerId, turn, out precomputedEnum, out abilityId);
                            if (!string.IsNullOrEmpty(result)) return result;
                        }
                    }
                    precomputedEnum = EnemyActionType.None;
                    return "";

                case BTNodeType.Action:
                    precomputedEnum = node.PrecomputedActionEnum;
                    abilityId = node.AbilityId;
                    return node.Action ?? "";

                default:
                    precomputedEnum = EnemyActionType.None;
                    return "";
            }
        }

        public static bool EvaluateCondition(
            BTCachedNode node,
            int enemyId,
            ComponentStore store,
            int playerId)
        {
            if (store == null) return false;
            // 手工构造的节点（ConditionEnum == Unknown 但 Condition 字符串非空）走字符串回退，
            // 与旧行为完全一致；构建器生成的树永远走枚举分支。
            switch (node.ConditionEnum)
            {
                case BTConditionKind.TargetInRange:
                {
                    float ex = store.PositionX[enemyId], ey = store.PositionY[enemyId];
                    float px = store.PositionX[playerId], py = store.PositionY[playerId];
                    float dist = Math.Abs(ex - px) + Math.Abs(ey - py);
                    return Compare(dist, node.Value, node.OperatorEnum);
                }
                case BTConditionKind.HealthBelow:
                {
                    float h = store.EnemyHealth[enemyId], mh = store.EnemyMaxHealth[enemyId];
                    if (mh <= 0f) return false;
                    return Compare(h / mh, node.Value, node.OperatorEnum);
                }
                case BTConditionKind.CanAttack:
                {
                    if (!store.IsEnemyAttackReady(enemyId)) return false;
                    float ex = store.PositionX[enemyId], ey = store.PositionY[enemyId];
                    float px = store.PositionX[playerId], py = store.PositionY[playerId];
                    return Compare(Math.Abs(ex - px) + Math.Abs(ey - py), 1.5f, node.OperatorEnum);
                }
                case BTConditionKind.IsCharging:
                    return Compare(store.GetEnemyAIChargeCounter(enemyId), 0, BTOperatorKind.Gt);
                case BTConditionKind.Unknown:
                    return EvaluateConditionByString(node, enemyId, store, playerId);
                default:
                    return false;
            }
        }

        /// <summary>字符串条件回退：仅手工构造节点使用，语义与旧 EvaluateCondition 完全一致。</summary>
        private static bool EvaluateConditionByString(
            BTCachedNode node,
            int enemyId,
            ComponentStore store,
            int playerId)
        {
            switch (node.Condition)
            {
                case "target_in_range":
                {
                    float ex = store.PositionX[enemyId], ey = store.PositionY[enemyId];
                    float px = store.PositionX[playerId], py = store.PositionY[playerId];
                    float dist = Math.Abs(ex - px) + Math.Abs(ey - py);
                    return Compare(dist, node.Value, BTCachedTreeBuilder.MapOperator(node.Operator));
                }
                case "health_below":
                {
                    float h = store.EnemyHealth[enemyId], mh = store.EnemyMaxHealth[enemyId];
                    if (mh <= 0f) return false;
                    return Compare(h / mh, node.Value, BTCachedTreeBuilder.MapOperator(node.Operator));
                }
                case "can_attack":
                {
                    if (!store.IsEnemyAttackReady(enemyId)) return false;
                    float ex = store.PositionX[enemyId], ey = store.PositionY[enemyId];
                    float px = store.PositionX[playerId], py = store.PositionY[playerId];
                    return Compare(Math.Abs(ex - px) + Math.Abs(ey - py), 1.5f, BTCachedTreeBuilder.MapOperator(node.Operator));
                }
                case "is_charging":
                    return Compare(store.GetEnemyAIChargeCounter(enemyId), 0, BTOperatorKind.Gt);
                default:
                    return false;
            }
        }

        internal static bool Compare(float lhs, float rhs, BTOperatorKind op)
        {
            return op switch
            {
                BTOperatorKind.Gt => lhs > rhs,
                BTOperatorKind.Lt => lhs < rhs,
                BTOperatorKind.Gte => lhs >= rhs,
                BTOperatorKind.Lte => lhs <= rhs,
                BTOperatorKind.Eq => lhs == rhs,
                BTOperatorKind.Neq => lhs != rhs,
                _ => lhs <= rhs,
            };
        }
    }

    // ============================================================
    // Builder — converts dictionary-based BehaviorTreeDef → flat array BTCachedTree
    // Called once at startup or first use, not in hot path
    // ============================================================

    public static class BTCachedTreeBuilder
    {
        /// <summary>
        /// Convert action string to EnemyActionType at build time.
        /// Same mapping as EnemyAISystem.StringToActionEnum — eliminates per-frame conversion.
        /// </summary>
        private static EnemyActionType MapActionToEnum(string action)
        {
            if (string.IsNullOrEmpty(action))
                return EnemyActionType.None;

            // Extract base action (strip parameter suffix like "_1")
            int idx = action.LastIndexOf('_');
            if (idx > 0 && idx < action.Length - 1)
            {
                string suffix = action.Substring(idx + 1);
                if (float.TryParse(suffix, out _))
                    action = action.Substring(0, idx);
            }

            return action switch
            {
                "move_to_target" => EnemyActionType.MoveToTarget,
                "attack_melee"   => EnemyActionType.AttackMelee,
                "ranged_attack"  => EnemyActionType.RangedAttack,
                "charge_attack"  => EnemyActionType.ChargeAttack,
                "dodge"          => EnemyActionType.Dodge,
                "retreat"        => EnemyActionType.Retreat,
                "enemy_cast_self_heal"  => EnemyActionType.SelfHeal,
                "enemy_cast_aoe"        => EnemyActionType.AoeDamage,
                "enemy_cast_buff"      => EnemyActionType.BuffAllies,
                "enemy_cast_stun"      => EnemyActionType.StunAoe,
                "enemy_cast_slow"      => EnemyActionType.SlowAoe,
                _                => EnemyActionType.None,
            };
        }

        /// <summary>条件字符串 → 枚举（构建期一次映射；未知条件返回 Unknown）。</summary>
        internal static BTConditionKind MapCondition(string condition)
        {
            return condition switch
            {
                "target_in_range" => BTConditionKind.TargetInRange,
                "health_below" => BTConditionKind.HealthBelow,
                "can_attack" => BTConditionKind.CanAttack,
                "is_charging" => BTConditionKind.IsCharging,
                _ => BTConditionKind.Unknown,
            };
        }

        /// <summary>运算符字符串 → 枚举；未知/空运算符默认 &lt;=（与旧 Compare 的缺省分支一致）。</summary>
        internal static BTOperatorKind MapOperator(string op)
        {
            return op switch
            {
                ">" => BTOperatorKind.Gt,
                "<" => BTOperatorKind.Lt,
                ">=" => BTOperatorKind.Gte,
                "<=" => BTOperatorKind.Lte,
                "==" => BTOperatorKind.Eq,
                "!=" => BTOperatorKind.Neq,
                _ => BTOperatorKind.Lte,
            };
        }

        /// <summary>条件种类读取的输入；未知条件保守返回 All。</summary>
        private static BTInputMask InputsFor(BTConditionKind kind)
        {
            return kind switch
            {
                BTConditionKind.TargetInRange => BTInputMask.Position,
                BTConditionKind.HealthBelow => BTInputMask.EnemyHealth,
                BTConditionKind.CanAttack => BTInputMask.Position | BTInputMask.AttackReady,
                BTConditionKind.IsCharging => BTInputMask.Charge,
                _ => BTInputMask.All,
            };
        }

        public static BTCachedTree Build(BehaviorTreeDef bt)
        {
            if (bt == null || bt.Nodes == null || string.IsNullOrEmpty(bt.RootId))
                return null;

            var cached = new BTCachedTree { MonsterType = bt.MonsterType };

            // Index: nodeId → array index
            var nodeIds = new List<string>(bt.Nodes.Keys);
            var indexMap = new Dictionary<string, int>(nodeIds.Count);
            for (int i = 0; i < nodeIds.Count; i++)
                indexMap[nodeIds[i]] = i;

            // Flatten nodes into array — single pass over bt.Nodes
            cached.Nodes = new BTCachedNode[nodeIds.Count];
            foreach (var kvp in bt.Nodes)
            {
                int nodeIdx = indexMap[kvp.Key];
                var n = kvp.Value;

                int[] childIndices = (n.Children == null || n.Children.Length == 0)
                    ? Array.Empty<int>()
                    : n.Children
                        .Select(c => indexMap.TryGetValue(c, out var idx) ? idx : -1)
                        .Where(idx => idx >= 0)
                        .ToArray();

                cached.Nodes[nodeIdx] = new BTCachedNode
                {
                    Id = n.Id,
                    Type = Enum.TryParse<BTNodeType>(n.Type, out var t) ? t : BTNodeType.Action,
                    Action = n.Action,
                    Condition = n.Condition,
                    Operator = n.Operator ?? "<=",
                    Value = n.Value,
                    Children = childIndices,
                    PrecomputedActionEnum = n.Type == "Action" ? MapActionToEnum(n.Action ?? "") : EnemyActionType.None,
                    AbilityId = n.AbilityId,
                    ConditionEnum = n.Type == "Condition" ? MapCondition(n.Condition) : BTConditionKind.Unknown,
                    OperatorEnum = MapOperator(n.Operator ?? "<="),
                };
            }

            // 推导整棵树的输入依赖掩码：只汇总条件节点读取的输入；无条件节点的树掩码为 None
            // （动作恒定，缓存永不失效——与旧逻辑等价，旧逻辑下这种树的每次评估结果也恒定）。
            BTInputMask mask = BTInputMask.None;
            foreach (var node in cached.Nodes)
            {
                if (node.Type == BTNodeType.Condition)
                    mask |= InputsFor(node.ConditionEnum);
            }
            cached.InputMask = mask;
            cached.InputMaskComputed = true;

            if (indexMap.TryGetValue(bt.RootId, out var rootIdx))
                cached.Root = cached.Nodes[rootIdx];

            cached.SimpleProgram = BTSimpleProgram.Compile(cached.Root, cached.Nodes);
            return cached;
        }
    }
}
