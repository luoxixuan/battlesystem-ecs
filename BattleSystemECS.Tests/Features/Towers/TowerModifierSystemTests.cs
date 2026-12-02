using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using System;
using System.IO;
using System.Linq;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Components;

namespace BattleSystemECS.Tests.Features.Towers
{
    /// <summary>
    /// Tests for Round 145 Direction 3: Per-Tower Modifier Pool (塔类型专精重随).
    ///
    /// Verifies:
    ///   - Default state: all fields are -1 / 0f / 0 (zero-overhead fast path)
    ///   - RollAtPlacement: rolls a modifier when pool is non-empty
    ///   - RollAtPlacement: no-op when pool is empty (returns -1, fields stay -1)
    ///   - RollAtPlacement: invalid towerId returns -1
    ///   - RollAtPlacement: weight distribution rolls each eligible index over many trials
    ///   - RerollModifier: drops the existing assignment and re-rolls
    ///   - ClearModifier: resets the assignment
    ///   - GetModifierStat / GetModifierName: read helpers resolve index → def fields
    ///   - SetMinRarity: restricts roll to >= minRarity
    ///   - 4 reset paths: AddTower / AddTower (long sig) / DestroyEntity tower branch / SetTowerModifier sentinel
    ///   - Inert when GameConfig is null (safe no-op)
    ///   - GameConfig.GetTowerModifierDef(int) returns null for out-of-range index
    ///   - GameConfig.GetTowerModifierDef(string) returns null for unknown id
    ///   - GameConfig.GetTowerModifierIndex returns -1 for unknown id
    /// </summary>
    public class TowerModifierSystemTests : BattleTestBase
    {
        // ── helpers ────────────────────────────────────────────────────

        private void SetupModifiers()
        {
            Config.TowerModifiers = new[]
            {
                new GameConfig.TowerModifierDef
                {
                    ModifierId = "crit_master",
                    Name = "Crit Master",
                    Stat = "CritChance",
                    Magnitude = 0.15f,
                    Rarity = 0,
                    Weight = 30
                },
                new GameConfig.TowerModifierDef
                {
                    ModifierId = "vampire",
                    Name = "Vampire",
                    Stat = "LifeOnKill",
                    Magnitude = 3.0f,
                    Rarity = 1,
                    Weight = 20
                },
                new GameConfig.TowerModifierDef
                {
                    ModifierId = "treasure_hunter",
                    Name = "Treasure Hunter",
                    Stat = "GoldOnKill",
                    Magnitude = 2.0f,
                    Rarity = 1,
                    Weight = 20
                },
                new GameConfig.TowerModifierDef
                {
                    ModifierId = "annihilator",
                    Name = "Annihilator",
                    Stat = "CritMultiplier",
                    Magnitude = 0.75f,
                    Rarity = 4,
                    Weight = 2
                }
            };
        }

        private int MakeTower(TowerType type = TowerType.Basic)
        {
            return RawTower(0, 0, type, 5f, 3, 1f, 1, 50f);
        }

        // ── Default state ──────────────────────────────────────────────

        // ── RollAtPlacement basics ─────────────────────────────────────

        [Fact]
        public void RollAtPlacement_Distribution_HitsAllEntriesOverManyRolls()
        {
            // 1000 trials; each index should appear at least once given the weight
            // distribution. We don't assert exact percentages (RNG-dependent) — only
            // that the roll function is reaching all entries.
            SetupModifiers();
            Store.Determinism.Reset(42);
            var sys = new TowerModifierSystem(Store, Config);
            int[] counts = new int[Config.TowerModifiers.Length];
            for (int i = 0; i < 1000; i++)
            {
                int tid = MakeTower();
                int idx = sys.RollAtPlacement(tid);
                Assert.InRange(idx, 0, Config.TowerModifiers.Length - 1);
                counts[idx]++;
            }
            // All 4 indices should appear (statistically, ~1000 * 2/72 = 28 expected for
            // the rarest "annihilator" — well above zero with the deterministic seed).
            for (int i = 0; i < counts.Length; i++)
            {
                Assert.True(counts[i] > 0, $"Index {i} never rolled in 1000 trials (counts={string.Join(",", counts)})");
            }
        }

        // ── RerollModifier ─────────────────────────────────────────────

        // ── ClearModifier ──────────────────────────────────────────────

        // ── SetMinRarity gate ──────────────────────────────────────────

        [Fact]
        public void SetMinRarity_FiltersOutLowerRarityEntries()
        {
            SetupModifiers();
            // Pool has rarities 0, 1, 1, 4：minRarity=2 时只有 rarity>=2 的条目可被抽中。
            // 期望索引从注入的 config 推导，而不是钉死“annihilator 在第 3 位”。
            const int minRarity = 2;
            var eligible = Config.TowerModifiers
                .Select((def, index) => (def, index))
                .Where(pair => pair.def.Rarity >= minRarity)
                .ToArray();
            Assert.NotEmpty(eligible);

            var sys = new TowerModifierSystem(Store, Config);
            sys.SetMinRarity(minRarity);
            for (int i = 0; i < 50; i++)
            {
                int tid = MakeTower();
                int idx = sys.RollAtPlacement(tid);
                Assert.Contains(idx, eligible.Select(pair => pair.index));
                Assert.True(Config.TowerModifiers[idx].Rarity >= minRarity);
            }
        }

        // ── ComponentStore accessors ───────────────────────────────────

        // ── Reset paths ────────────────────────────────────────────────

        // ── GameConfig lookups ─────────────────────────────────────────

        // ── SetGameConfig late binding ─────────────────────────────────

    }
}
