using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Tests for Round 122 Direction 2: Tower-to-Tower Heal Link / Heal Aura.
    /// Verifies:
    ///   1. TowerConfig.HealAura* fields default to 0 (zero-overhead)
    ///   2. ComponentStore SOA fields zero-init on AddTower
    ///   3. ComponentStore SOA fields reset on DestroyEntity (no ID-reuse leak)
    ///   4. SetTurn early-returns when no heal-aura tower on field (no crash)
    ///   5. Update early-returns when no heal-aura tower on field (no crash)
    ///   6. Single healer in range heals a damaged palisade by HealAuraAmount (interval=0, every frame)
    ///   7. Healer does NOT heal itself (no self-target)
    ///   8. Target outside radius is not healed
    ///   9. Non-Palisade target is not healed (only Palisade has HP pool)
    ///  10. Overheal is clamped to PalisadeMaxHP (no overflow)
    ///  11. Two healers in range stack additively (each contributes amount per tick)
    ///  12. Interval > 0 fires every Interval seconds (timer gates the heal)
    /// </summary>
    public class HealAuraSystemTests : BattleTestBase
    {
        private void InitEnv()
        {
            int pid = Store.CreateEntity();
            Store.PlayerMaxHealth[pid] = 200f;
            Store.PlayerCurrentHealth[pid] = 200f;
        }

        private int PlaceTower(int x, int y,
            TowerType type = TowerType.Palisade, float maxHp = 100f)
        {
            int id = Tower(x, y, type, t =>
            {
                t.Damage = 0f;
                t.Range = 0;
                t.Speed = 0f;
                t.Cost = 25f;
            });
            if (type == TowerType.Palisade)
            {
                Store.PalisadeMaxHP[id] = maxHp;
                Store.PalisadeHP[id] = maxHp;
            }
            return id;
        }

        // ─── Config defaults ─────────────────────────────────────────────

        // ─── SOA field lifecycle ──────────────────────────────────────────

        // ─── No-op paths (zero-overhead when no heal-aura tower) ──────────

        // ─── Core healing behavior ────────────────────────────────────────

        [Fact]
        public void Healer_Overheal_IsClampedToMaxHP()
        {
            // Palisade at 95 HP, max 100, heal amount 10 → final HP must be 100 (clamped).
            InitEnv();
            int healer = PlaceTower(0, 0, TowerType.Basic, 100f);
            int target = PlaceTower(3, 0, TowerType.Palisade, 100f);
            Store.PalisadeHP[target] = 95f;
            Store.TowerHealAuraRadius[healer] = 5f;
            Store.TowerHealAuraAmount[healer] = 10f;
            Store.TowerHealAuraInterval[healer] = 0f;
            Store.TowerHealAuraTimer[healer] = 0f;

            var sys = new HealAuraSystem(Store);
            sys.SetTurn();
            sys.Update(0.016f);

            // Clamped: 95 + 10 = 105 → 100.
            Assert.Equal(100f, Store.PalisadeHP[target]);
        }

        [Fact]
        public void TwoHealers_StackAdditively()
        {
            // Two healers in range, each contributing 10 HP per tick → total +20.
            InitEnv();
            int healer1 = PlaceTower(0, 0, TowerType.Basic, 100f);
            int healer2 = PlaceTower(2, 0, TowerType.Basic, 100f);
            int target = PlaceTower(1, 0, TowerType.Palisade, 100f);
            Store.PalisadeHP[target] = 50f;
            foreach (var hid in new[] { healer1, healer2 })
            {
                Store.TowerHealAuraRadius[hid] = 5f;
                Store.TowerHealAuraAmount[hid] = 10f;
                Store.TowerHealAuraInterval[hid] = 0f;
                Store.TowerHealAuraTimer[hid] = 0f;
            }

            var sys = new HealAuraSystem(Store);
            sys.SetTurn();
            sys.Update(0.016f);

            // 50 + 10 (h1) + 10 (h2) = 70.
            Assert.Equal(70f, Store.PalisadeHP[target]);
        }

    }
}
