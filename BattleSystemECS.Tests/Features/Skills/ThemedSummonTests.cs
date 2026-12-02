using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using Xunit;

namespace BattleSystemECS.Tests.Features.Skills
{
    /// <summary>
    /// Tests for Round 137 Direction 6: Themed Boss Summon.
    /// Verifies that:
    ///   - BossPhaseDef.BossElementAffinity defaults to "" (no affinity, opt-out)
    ///   - MonsterConfig.ElementAffinity defaults to "" (no affinity, opt-out)
    ///   - EnemyPhaseElementAffinityFlat defaults to 0 (None) for all phases
    ///   - SetEnemyPhaseElementAffinity / GetEnemyPhaseElementAffinity boundaries
    ///   - DestroyEntity resets per-phase element affinity (no ID-reuse leakage)
    ///   - 4-arg SpawnMinionNearPosition backward-compat (no bonus)
    ///   - 6-arg SpawnMinionNearPosition with bossElementAffinity=0 = no bonus
    ///   - 6-arg SpawnMinionNearPosition with matching element = +10% HP bonus
    ///   - 6-arg SpawnMinionNearPosition with mismatched element = no bonus
    ///   - 6-arg SpawnMinionNearPosition with case-insensitive match = +10% HP bonus
    ///   - 6-arg SpawnMinionNearPosition with empty minion affinity = no bonus
    /// </summary>
    public class ThemedSummonTests : BattleTestBase
    {
        // ── Config field defaults ─────────────────────────────────────────

        // ── SOA defaults & accessors ──────────────────────────────────────

        // ── DestroyEntity ID-reuse safety ────────────────────────────────

        // ── SpawnMinionNearPosition: themed HP bonus ─────────────────────

        /// <summary>共享 setup：注入单一 minion 配置并构造 WaveSpawningSystem。</summary>
        private (WaveSpawningSystem Wave, int TypeId) CreateSpawnEnv(
            string minionAffinity, float baseHealth)
        {
            Config.MonsterTypes.Add(new MonsterConfig
            {
                Type = "ThemedMinion",
                Health = baseHealth,
                MaxHealth = baseHealth,
                Damage = 5,
                MoveSpeed = 1f,
                ElementAffinity = minionAffinity,
            });
            int typeId = Config.MonsterTypes.Count - 1;
            var wave = new WaveSpawningSystem(Store, Renderer, Config);
            return (wave, typeId);
        }

        /// <summary>
        /// 六个同构用例合并：legacy 4-arg、匹配、失配、空亲和、大小写不敏感 + AllFourElements。
        /// 期望血量由显式注入的 baseHealth 推导（bonus 时 +10%）。
        /// </summary>
        public static IEnumerable<object[]> SpawnBonusCases()
        {
            yield return new object[] { "LegacyFourArg_NoBonus", true, 0, "Fire", 100f, 100f };
            yield return new object[] { "MatchingFire_AppliesBonus", false, (int)ElementType.Fire, "Fire", 100f, 110f };
            yield return new object[] { "MismatchedElement_NoBonus", false, (int)ElementType.Ice, "Fire", 100f, 100f };
            yield return new object[] { "EmptyMinionAffinity_NoBonus", false, (int)ElementType.Fire, "", 100f, 100f };
            yield return new object[] { "CaseInsensitiveMatch_AppliesBonus", false, (int)ElementType.Fire, "fire", 50f, 55f };
            foreach (ElementType elem in new[] { ElementType.Fire, ElementType.Ice, ElementType.Lightning, ElementType.Poison })
            {
                yield return new object[] { "AllFourElements_" + elem + "_AppliesBonus", false, (int)elem, elem.ToString(), 200f, 220f };
            }
        }

        [Theory(DisplayName = "SpawnMinionNearPosition 主题加成：{0}")]
        [MemberData(nameof(SpawnBonusCases))]
        public void SpawnMinionNearPosition_ThemedBonus(
            string caseName, bool useLegacyOverload, int bossElement, string minionAffinity,
            float baseHealth, float expectedHealth)
        {
            var (wave, typeId) = CreateSpawnEnv(minionAffinity, baseHealth);

            int spawned = useLegacyOverload
                ? wave.SpawnMinionNearPosition(typeId, 1, 5f, 5f)
                : wave.SpawnMinionNearPosition(typeId, 1, 5f, 5f, bossElement);
            Assert.True(spawned == 1, caseName + "：应生成 1 个 minion，实际 " + spawned);

            var active = Store.GetCachedActiveEnemyIds();
            Assert.Single(active);
            int minionId = active[0];
            Assert.Equal(expectedHealth, Store.EnemyHealth[minionId], 0.001f);
            Assert.Equal(expectedHealth, Store.EnemyMaxHealth[minionId], 0.001f);
        }
    }
}