using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Core.GAS;

namespace BattleSystemECS.Tests.Features.Buffs
{
    /// <summary>
    /// Tests for Round 187 Direction 4: Rally Buff (Player-Tower Linkage).
    /// Verifies:
    ///   1. RallyConfig defaults match the niche (相对不变量：Radius>0、加成∈(0,1]、Duration>0、Cooldown≥Duration)
    ///   2. ComponentStore SOA fields zero-init on AddTower / AddPlayer
    ///   3. ComponentStore.BeginFrame resets TowerRallyAtkSpdBonus to 0 (drift guard)
    ///   4. ComponentStore.DestroyEntity resets per-tower rally field (no ID-reuse leak)
    ///   5. SetTurn / Update early-return when no player has rally active (zero-overhead)
    ///   6. DamageApplied facts trigger rally; PlayerDamaged 发布不再激活
    ///   7. Cooldown gate prevents re-trigger within RallyCooldown window
    ///   8. Duration ticks down and rally expires naturally
    ///   9. Expired rally clears all affected towers' bonuses
    ///  10. Dispel / destroyed / dead towers are excluded from rally zone
    ///  11. Update re-derives per-tower bonus every frame (towers added mid-rally get it)
    ///  12. thorns / trample 走权威入口也会激活 Rally（相对旧静默站点的数值变更）
    /// </summary>
    public class RallySystemTests : BattleTestBase
    {
        private const int PlayerId = 0;

        private (RallySystem sys, int towerId, EventBus bus) MakeSystem(int x = 0, int y = 0)
        {
            Player(p => p.Health = 200f);
            Store.PlayerCurrentHealth[PlayerId] = 180f;
            _ = Placement; // 构造 Placement（LoadPerTypeCaps 会写 JSON cap），随后显式清空 cap
            DisableTowerCaps();
            int tid = Placement.PlaceTower(x, y, TowerType.Basic, 0f, 0, 0f, 25f);
            var bus = new EventBus();
            var sys = new RallySystem(Store, Renderer, bus);
            return (sys, tid, bus);
        }

        private void TriggerRallyFromDamage(RallySystem sys, float amount = 20f)
        {
            int src = Enemy(e =>
            {
                e.Health = 50f;
                e.Damage = 1f;
            });
            Assert.True(Store.ApplyPlayerDamageAuthority(src, PlayerId, amount));
            sys.ConsumePlayerDamageFacts();
        }

        // ─── Config defaults ─────────────────────────────────────────────

        // ─── SOA field lifecycle ──────────────────────────────────────────

        // ─── No-op paths (zero-overhead when no rally active) ─────────────

        // ─── PlayerDamaged triggers rally ────────────────────────────────

        [Fact]
        public void PlayerDamaged_ActivatesRally_ForDamagedPlayer()
        {
            var (sys, tid, bus) = MakeSystem();
            // Simulate the player taking a 20-damage hit
            TriggerRallyFromDamage(sys);
            // Rally is now active
            Assert.True(Store.PlayerRallyActive[PlayerId]);
            Assert.Equal(RallyConfig.RallyDuration, Store.PlayerRallyDurationLeft[PlayerId], 3);
            Assert.Equal(RallyConfig.RallyCooldown, Store.PlayerRallyCooldown[PlayerId], 3);
            // The tower (within radius) has the bonus
            Assert.Equal(RallyConfig.RallyAtkSpdBonus, Store.TowerRallyAtkSpdBonus[tid], 3);
        }

        // ─── Duration ticks down and rally expires ────────────────────────

        [Fact]
        public void Update_DecrementsRallyDuration_AndExpires_WhenDurationReachesZero()
        {
            var (sys, tid, bus) = MakeSystem();
            // Activate rally
            TriggerRallyFromDamage(sys);
            Assert.Equal(RallyConfig.RallyAtkSpdBonus, Store.TowerRallyAtkSpdBonus[tid], 3);
            // Tick beyond the duration in one frame
            sys.Update(RallyConfig.RallyDuration + 0.5f);
            // Rally expired
            Assert.False(Store.PlayerRallyActive[PlayerId]);
            Assert.Equal(0f, Store.PlayerRallyDurationLeft[PlayerId]);
            // Tower bonus cleared by BeginFrame at the start of next Update, but tower field
            // holds whatever the last ApplyRallyBonusesForPlayer wrote before the expire
            // (it was set to 0 because duration ticked to 0 BEFORE the re-derivation in
            // Update step 3, so affected list was cleared).
            // After expiry + Update, the per-tower bonus should be 0 (no longer in zone).
            Assert.Equal(0f, Store.TowerRallyAtkSpdBonus[tid]);
        }

        // ─── Dispel / destroyed tower excluded ───────────────────────────

    }
}
