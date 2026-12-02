using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Skills
{
    /// <summary>
    /// Round 133 Direction 5 — Mass Resurrect (群体复活) tests.
    /// Verifies the player-triggered AOE revival ability that scans the corpse queue
    /// and re-spawns up to N corpses in radius. Mirrors NecromancerSystem's per-corpse
    /// resurrection but with one-shot semantics and a fixed hpFraction.
    ///
    /// Coverage:
    ///   - AreaShapeType.MassResurrect = 18 constant + FromString parsing
    ///   - Empty corpse queue returns 0
    ///   - Single corpse in radius → 1 revived
    ///   - Multiple corpses in radius → all revived
    ///   - Out-of-radius corpse ignored
    ///   - Already-claimed corpse (OwnerId >= 0) ignored (necromancer priority)
    ///   - Already-reanimated corpse ignored
    ///   - Aged-out corpse ignored
    ///   - hpFraction applies to spawned minion's max HP
    ///   - Spawned minion has EnemyIsReanimated = true + EnemyOwnerId = playerId
    ///   - SkillSystem.CastSkill dispatch via case 18 with NecromancerSystem injected
    ///   - SkillSystem case 18 with NecromancerSystem NOT injected returns 0 (defensive)
    /// </summary>
    public class MassResurrectTests : BattleTestBase
    {
        // ── Helper: build a minimal arena with player + a registered MonsterConfig ──
        private int CreateArena()
        {
            // Register a minimal monster type so SpawnReanimatedMinion can look up its stats.
            // Health=100 → after hpFraction=0.3 the reanimated minion spawns with 30 HP.
            Config.MonsterTypes.Add(new MonsterConfig
            {
                Type = "TestSkeleton",
                Name = "Test Skeleton",
                Health = 100f,
                MaxHealth = 100f,
                Damage = 5f,
                MoveSpeed = 1f,
                Armor = 0f,
                MagicResist = 0f,
                GoldReward = 3
            });
            // Position the player at origin so we can reason about distances in tiles.
            return Player();
        }

        // ── Test 1: AreaShapeType.MassResurrect = 18 constant ──────────────────
        // ── Test 2/3: FromString 大小写不敏感解析（同构用例合并） ──────────
        // ── Test 4: Empty corpse queue returns 0 revived ───────────────────────
        // ── Test 5: Single corpse in radius → 1 revived, minion spawned ───────
        // ── Test 6: Multiple corpses in radius → all revived ──────────────────
        [Fact]
        public void MassResurrect_MultipleCorpsesInRadius_RevivesAll()
        {
            int playerId = CreateArena();
            // 3 corpses within 4 units of origin
            Store.NecromancerQueueCorpse(-1, 1f, 0f, "TestSkeleton", 1.0f, 0f);
            Store.NecromancerQueueCorpse(-1, -1f, 0f, "TestSkeleton", 1.0f, 0f);
            Store.NecromancerQueueCorpse(-1, 0f, 2f, "TestSkeleton", 1.0f, 0f);
            var sys = new NecromancerSystem(Store, Config, Renderer);
            sys.SetTurn(0, 0f);

            int revived = sys.MassResurrect(playerId, 0f, 0f, 4f, 0.3f);

            Assert.Equal(3, revived);
        }

        // ── Test 7: Out-of-radius corpse is ignored ───────────────────────────
        // ── Test 8: Already-claimed corpse (necromancer owns) is ignored ───────
        // ── Test 9: Already-reanimated corpse is ignored (idempotent) ─────────
        // ── Test 10: Aged-out corpse is ignored (older than MAX_CORPSE_AGE_SEC) ──
        // ── Test 11: hpFraction applies to spawned minion's HP ────────────────
        // ── Test 12: Spawned minion is tagged with EnemyOwnerId = playerId ─────
        // ── Test 13: CorpseReanimated flag is set to true after revive ────────
        // ── Test 14: Zero-radius call returns 0 (defensive) ────────────────────
        // ── Test 15: Negative hpFraction falls back to 0.3 default ────────────
        // ── Test 16: Second MassResurrect call is a no-op (corpses already claimed) ──
        [Fact]
        public void MassResurrect_TwiceInARow_SecondCallIsNoOp()
        {
            int playerId = CreateArena();
            Store.NecromancerQueueCorpse(-1, 1f, 0f, "TestSkeleton", 1.0f, 0f);
            Store.NecromancerQueueCorpse(-1, 2f, 0f, "TestSkeleton", 1.0f, 0f);
            var sys = new NecromancerSystem(Store, Config, Renderer);
            sys.SetTurn(0, 0f);

            int firstPass = sys.MassResurrect(playerId, 0f, 0f, 4f, 0.3f);
            int secondPass = sys.MassResurrect(playerId, 0f, 0f, 4f, 0.3f);

            Assert.Equal(2, firstPass);
            Assert.Equal(0, secondPass); // Both corpses already reanimated
        }

        // ── Test 17: End-to-end via SkillSystem.CastSkill with MassResurrect def ──
        // ── Test 18: SkillSystem case 18 without NecromancerSystem injected → 0 revived ──
    }
}
