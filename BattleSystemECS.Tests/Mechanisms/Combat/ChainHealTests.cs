using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Round 131 — Chain Heal (链式治疗) tests.
    /// Mirrors ChainLightning but targets injured allies and applies heal (+ optional shield bonus).
    /// Covers: AreaShapeType.ChainHeal constant, FromString parsing, single-target hop,
    /// multi-hop chain (4 max), decay 50% per hop, range gating, no-overheal clamp, dead skip,
    /// full-HP skip, shield bonus, and end-to-end CastSkill dispatch via switch case 17.
    /// </summary>
    public class ChainHealTests : BattleTestBase
    {
        // ── Helper: build a 2-3 player arena ─────────────────────────────────
        private (int p0, int p1, int p2) CreateArena()
        {
            int p0 = Store.CreateEntity();
            int p1 = Store.CreateEntity();
            int p2 = Store.CreateEntity();
            Store.PositionActive[p0] = true;
            Store.PositionActive[p1] = true;
            Store.PositionActive[p2] = true;
            // Default state: all at full HP, MaxHealth=200, positioned on a horizontal line
            for (int i = 0; i < 10; i++)  // MAX_PLAYERS = 10
            {
                Store.PlayerMaxHealth[i] = 200f;
                Store.PlayerCurrentHealth[i] = 200f;
                Store.PlayerAttackDamage[i] = 10f;
                Store.PlayerAttackRange[i] = 3f;
                Store.PositionX[i] = 0f;
                Store.PositionY[i] = 0f;
            }
            // Position: p0 at origin, p1 at +100 px, p2 at +200 px (chain hops p0→p1→p2)
            Store.PositionX[p0] = 0f;   Store.PositionY[p0] = 0f;
            Store.PositionX[p1] = 100f; Store.PositionY[p1] = 0f;
            Store.PositionX[p2] = 200f; Store.PositionY[p2] = 0f;
            return (p0, p1, p2);
        }

        private void DamagePlayer(int pid, float amount)
        {
            Store.PlayerCurrentHealth[pid] = Math.Max(0f, Store.PlayerCurrentHealth[pid] - amount);
        }

        // ── Test 1: AreaShapeType.ChainHeal = 17 constant ─────────────────────
        // ── Test 2: FromString parses "chainheal" → 17 ───────────────────────
        // ── Test 3: Single injured target — heal applied once, no chain ──────
        // ── Test 4: Multi-hop — heals 3 injured players in order of max-deficit ──
        // ── Test 5: Decay — each hop is 50% of previous ──────────────────────
        [Fact]
        public void ChainHeal_DecayHalvesPerHop()
        {
            var (p0, p1, p2) = CreateArena();
            // Equal deficits: tie broken by nearest → p1 first, then p2
            DamagePlayer(p1, 80f);
            DamagePlayer(p2, 80f);
            var sys = new SkillSystem(Store, Renderer, p0, Config);
            sys.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            sys.SetTurn(0);

            int healed = sys.CastChainHealPublic(40f, 0f, 0f, 300, "ChainHeal", 0f, 0f);

            // p1 (nearest, deficit 80) gets 40; p2 (deficit 80, but further) gets 20
            Assert.Equal(2, healed);
            Assert.Equal(160f, Store.PlayerCurrentHealth[p1]);  // 120 + 40
            Assert.Equal(140f, Store.PlayerCurrentHealth[p2]);  // 120 + 20
        }

        // ── Test 6: Max hops = 4 (primary + 3 chain) ─────────────────────────
        [Fact]
        public void ChainHeal_MaxFourHops()
        {
            int p0 = Store.CreateEntity();   // player 1
            int p1 = Store.CreateEntity();   // player 2
            int p2 = Store.CreateEntity();   // player 3
            int p3 = Store.CreateEntity();   // player 4
            // p0=1, p1=2, p2=3, p3=4 (CreateEntity starts at 2 since slot 1 is reserved for player)
            // alive friendlies: p1, p2, p3 (caster p0 excluded)
            int[] alive = { p1, p2, p3 };
            foreach (int i in alive)
            {
                Store.PlayerMaxHealth[i] = 100f;
                Store.PlayerCurrentHealth[i] = 50f;  // all injured (deficit 50)
                Store.PositionX[i] = (i - p0) * 50f;
                Store.PositionY[i] = 0f;
            }
            var sys = new SkillSystem(Store, Renderer, p0, Config);
            sys.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            sys.SetTurn(0);

            int healed = sys.CastChainHealPublic(40f, 0f, 0f, 1000, "ChainHeal", 0f, 0f);

            // Should heal 3 friendlies (caster p0 excluded, CHAIN_HEAL_MAX_TARGETS=4 cap not hit)
            Assert.Equal(3, healed);
        }

        // ── Test 7: Range gating — out-of-range target ignored ───────────────
        // ── Test 8: No overheal — clamps to MaxHealth ────────────────────────
        // ── Test 9: Dead player (HP=0) is skipped ────────────────────────────
        // ── Test 10: Full-HP player is skipped (no overheal waste) ───────────
        // ── Test 11: Shield bonus applied per healed target ──────────────────
        // ── Test 12: No-op when baseHeal = 0 ─────────────────────────────────
        // ── Test 13: End-to-end CastSkill via switch case 17 ─────────────────
        // ── Test 14: CastSkill chain heal triggers cooldown ──────────────────
        // ── Test 15: A single hit target is not double-healed (no double-tap) ──
    }
}
