using BattleSystemECS.Components;

namespace BattleSystemECS.Core
{
    // ── Event Data Transfer Objects ──
    // Typed payloads for the EventBus channels (see EventBus.cs).
    // The previous string-keyed GameEvents constants were removed: each event is now
    // a strongly-typed field on EventBus, so event names are checked at compile time
    // instead of by a string literal.

    public class PlayerDamagedEvent
    {
        public float Damage;
        public float RemainingHealth;
        public int AttackerId;
    }

    public class EnemyChargingEvent
    {
        public int EnemyId;
        public int Turn;
        public float Damage;
    }

    public class EnemyChargeReleasedEvent
    {
        public int EnemyId;
        public int Turn;
        public float Damage;
    }

    // On-Hit / On-Crit event DTOs (Round 67 — OnCrit/OnHitTaken trigger infrastructure)
    // EnemyHit fires for every successful damage instance applied to an enemy.
    // EnemyCrit is a *companion* event that ALSO fires when the hit was a crit
    // (handlers can subscribe to one or both). Keeping them as a pair lets
    // simple affix code subscribe to EnemyCrit only without filtering on IsCrit,
    // and lets OnHitTaken (e.g. "when struck, reflect X") use EnemyHit.
    //
    // AttackerKind: 0 = player attack, 1 = tower attack. TowerId is only valid
    // when AttackerKind == 1; PlayerId is only valid when AttackerKind == 0.
    public readonly struct EnemyHitEvent
    {
        public readonly int EnemyId;
        public readonly int AttackerId;       // playerId (AttackerKind=0) or towerId (AttackerKind=1)
        public readonly byte AttackerKind;    // 0=player, 1=tower
        public readonly float Damage;         // raw damage applied (post-resistance, pre-cap)
        public readonly bool IsCrit;          // true if the hit rolled as a critical strike

        public EnemyHitEvent(int enemyId, int attackerId, byte attackerKind, float damage, bool isCrit)
        {
            EnemyId = enemyId;
            AttackerId = attackerId;
            AttackerKind = attackerKind;
            Damage = damage;
            IsCrit = isCrit;
        }
    }

    // BossPhaseChanged event DTO (Round 129 Direction 2). Published by EnemyAISystem
    // whenever a boss enemy crosses a phase threshold. HealthFraction is the boss's HP
    // fraction AT THE TIME OF TRANSITION (i.e. just below the threshold). Turn is the
    // current frame/turn counter from EnemyAISystem.SetTurn.
    public class BossPhaseChangedEvent
 {
 public int EnemyId;
 public string BossTypeName; // monsterConfig.Type for the boss (e.g. "Dragon", "Lich")
 public int OldPhase; //0-indexed; phase1 =0
 public int NewPhase; //0-indexed; NewPhase > OldPhase
 public float HealthFraction; // enemyHealth / enemyMaxHealth at transition
 public int Turn; // game turn when transition fired
 }

 // SideQuestCompleted event DTO (Round201 Direction7). Published by ObjectiveSystem
 // on quest completion. QuestId is the string Id from SideQuestDef (e.g. "kill_30");
 // Type is the numeric quest type (0..4) for subscribers that key on type rather
 // than Id. GoldReward / SoulReward are the values granted to the player; subscribers
 // can replay them on UI but the system itself has already credited PlayerGold +
 // PlayerSoulCount at publish time.
 public class SideQuestCompletedEvent
 {
 public int PlayerId;
 public string QuestId;
 public int Type;
 public int GoldReward;
 public int SoulReward;
 }
}
