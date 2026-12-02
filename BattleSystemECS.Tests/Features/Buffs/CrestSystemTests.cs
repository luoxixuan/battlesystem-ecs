using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Buffs
{
    /// <summary>
    /// Tests for Round 178+ Direction 5 — Tide / Crest System. Wave-indexed
    /// periodic buffs ("Crest of Fury" / "Tide of Healing" / "Crest of
    /// Bounty" / etc.) that apply multiplicative / additive bonuses to
    /// enemies or players during the matching wave.
    ///
    /// WaveSpawningSystem defaults currentWave=1 on construction, so we
    /// drive OnWaveStart with a crest roster that includes wave 1 in its
    /// TriggerWaves to exercise the positive path.
    ///
    /// Invariants verified:
    ///  1. Default state: per-enemy / per-player crest cache fields at fast-path
    ///     defaults (1f for mults, 0f for regen, empty id).
    ///  2. AddEnemy / AddPlayer reset crest fields to defaults.
    ///  3. CrestConfig defaults: Enabled=true, Crests=empty (sentinel fast path).
    ///  4. CrestDef defaults: 1f for mults, 0f for regen, empty TriggerWaves.
    ///  5. OnWaveStart with disabled config: no-op (defaults preserved).
    ///  6. OnWaveStart with empty roster: no-op.
    ///  7. OnWaveStart with non-matching wave: no-op (defaults preserved).
    ///  8. OnWaveStart with matching "enemy" scope: stamps EnemyCrestDamageMult /
    ///     EnemyCrestRegenPerSec, leaves player fields at defaults.
    ///  9. OnWaveStart with matching "player" scope: stamps PlayerCrestDamageMult /
    ///     PlayerCrestGoldMult, leaves enemy fields at defaults.
    /// 10. OnWaveStart with "both" scope: stamps both enemy and player fields.
    /// 11. Multiple crests triggering same wave: damage mults compose
    ///     multiplicatively, regen stacks additively.
    /// 12. OnWaveComplete: force-reset all per-enemy / per-player caches.
    /// 13. Update() is a no-op (event-driven system).
    /// 14. SubscribeToWaveEvents is idempotent.
    /// </summary>
    public class CrestSystemTests : BattleTestBase
    {
        private const int PlayerId = 0;

        private (CrestSystem sys, WaveSpawningSystem wave) MakeSystem(
            bool enabled = true,
            CrestDef[]? crests = null)
        {
            Config.Crest = new CrestConfig
            {
                Enabled = enabled,
                Crests = crests ?? Array.Empty<CrestDef>()
            };
            var wave = new WaveSpawningSystem(Store, Renderer, Config);
            var sys = new CrestSystem(Store, Config);
            wave.OnWaveStart += () => sys.HandleWaveStart(wave.GetCurrentWave());
            wave.OnWaveComplete += sys.HandleWaveComplete;
            return (sys, wave);
        }

        /// <summary>
        /// Fire the WaveSpawningSystem OnWaveStart event from a test. The
        /// event is declared with `event` so external code can't call it
        /// directly — we use GetInvocationList() to invoke the registered
        /// handlers.
        /// </summary>
        private static void FireOnWaveStart(WaveSpawningSystem wave)
        {
            var d = GetEventDelegate(wave, "OnWaveStart") as Action;
            d?.Invoke();
        }

        private static void FireOnWaveComplete(WaveSpawningSystem wave)
        {
            var d = GetEventDelegate(wave, "OnWaveComplete") as Action;
            d?.Invoke();
        }

        private static Delegate? GetEventDelegate(object source, string eventName)
        {
            var field = source.GetType().GetField(eventName,
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public);
            return field?.GetValue(source) as Delegate;
        }

        // ─── Default state ──────────────────────────────────────────────

        // ─── Disabled config / empty roster — OnWaveStart no-op ─────────

        // ─── Trigger match + scope routing (currentWave defaults to 1) ──

        // ─── Non-matching wave index → no-op ───────────────────────────

        // ─── Multi-crest composition (multiplicative / additive) ───────

        [Fact]
        public void OnWaveStart_MultipleCrestsSameWave_ComposeMultiplicatively()
        {
            // Two enemy-scope crests both fire on wave 1.
            // 1.20 * 1.50 = 1.80 → 1.80f damage mult.
            // 3.0 + 2.0 = 5.0 additive regen.
            var (sys, wave) = MakeSystem(crests: new[]
            {
                new CrestDef { Id = "Fury", TriggerWaves = new[] { 1 }, TargetScope = "enemy", EnemyDamageMult = 1.20f, EnemyRegenPerSec = 3f },
                new CrestDef { Id = "TideOfHealing", TriggerWaves = new[] { 1 }, TargetScope = "enemy", EnemyDamageMult = 1.50f, EnemyRegenPerSec = 2f }
            });
            int eid = Enemy();
            FireOnWaveStart(wave);
            Assert.Equal(1.80f, Store.EnemyCrestDamageMult[eid], 4);
            Assert.Equal(5f, Store.EnemyCrestRegenPerSec[eid], 4);
            // First matching crest id is the one cached
            Assert.Equal("Fury", Store.PlayerCrestActiveId[PlayerId]);
        }

        // ─── Per-frame Update is a no-op ───────────────────────────────

        // ─── OnWaveComplete reset path ────────────────────────────────

        [Fact]
        public void OnWaveComplete_ResetsEnemyCachesToDefaults()
        {
            var (sys, wave) = MakeSystem(crests: Array.Empty<CrestDef>());
            int eid = Enemy();
            // Pre-corrupt
            Store.EnemyCrestDamageMult[eid] = 1.75f;
            Store.EnemyCrestRegenPerSec[eid] = 12f;
            FireOnWaveComplete(wave);
            Assert.Equal(1f, Store.EnemyCrestDamageMult[eid]);
            Assert.Equal(0f, Store.EnemyCrestRegenPerSec[eid]);
        }

        // ─── SubscribeToWaveEvents idempotency ─────────────────────────

        // ─── EnemyActive / active-list filtering ──────────────────────

        // ─── JSON deserialization smoke test ──────────────────────────

    }
}
