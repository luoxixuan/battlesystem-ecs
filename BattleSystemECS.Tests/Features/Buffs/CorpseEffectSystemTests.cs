using BattleSystemECS.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Components;

namespace BattleSystemECS.Tests.Features.Buffs
{
    /// <summary>
    /// Round 168 Direction 3 — Hallowed Ground tests.
    /// Verifies that a CorpseEffect of type 6 (HallowedGround) deals
    /// per-tick damage to enemies inside its radius.
    /// </summary>
    public class CorpseEffectSystemTests : BattleTestBase
    {
        private (CorpseEffectSystem sys, BuffSystem buff) CreateSystem()
        {
            int playerId = Player();
            var buff = new BuffSystem(Store, playerId, Renderer);
            var sys = new CorpseEffectSystem(Store, Config, buff, Renderer);
            return (sys, buff);
        }

        private void TickAdoptedDots(BuffSystem buff, float dt)
        {
            Store.GameplayEffectsRuntime.Tick(dt, ClockId.Combat);
            buff.Update(dt);
            buff.ResolveDotDamage();
        }

        private int AddEnemyAt(float x, float y, float hp)
        {
            return Enemy(e =>
            {
                e.X = x;
                e.Y = y;
                e.Health = hp;
                e.MaxHealth = hp;
            });
        }

        /// <summary>
        /// 公共骨架：按 effectType 创建位于原点的尸体效果区。
        /// duration / damagePerTick 可显式覆盖，其余字段使用各类型测试共享的默认表。
        /// </summary>
        private int AddZone(int effectType, float duration, float damagePerTick = float.NaN)
        {
            float dmg = float.IsNaN(damagePerTick)
                ? effectType switch
                {
                    6 => 4f,
                    7 => 3f,
                    8 => 2f,
                    9 => 0f,
                    10 => 30f,
                    _ => throw new ArgumentOutOfRangeException(nameof(effectType))
                }
                : damagePerTick;

            return effectType switch
            {
                6 => Store.AddCorpseEffect(x: 0f, y: 0f, effectType: 6, radius: 1.5f, duration: duration, damagePerTick: dmg, slowAmount: 1f, tickInterval: 1f),
                7 => Store.AddCorpseEffect(x: 0f, y: 0f, effectType: 7, radius: 1.2f, duration: duration, damagePerTick: dmg, slowAmount: 0.6f, tickInterval: 1f),
                8 => Store.AddCorpseEffect(x: 0f, y: 0f, effectType: 8, radius: 1.4f, duration: duration, damagePerTick: dmg, slowAmount: 1f, tickInterval: 1f, armorReduction: 0.30f, speedReduction: 0.20f),
                9 => Store.AddCorpseEffect(x: 0f, y: 0f, effectType: 9, radius: 1.8f, duration: duration, damagePerTick: dmg, slowAmount: 1f, tickInterval: 1f, missChance: 0.30f, enemySpeedBoost: 1.20f),
                10 => Store.AddCorpseEffect(x: 0f, y: 0f, effectType: 10, radius: 2.5f, duration: duration, damagePerTick: dmg, slowAmount: 1f, tickInterval: 1f, damageType: 1, visionReduction: 0.5f),
                _ => throw new ArgumentOutOfRangeException(nameof(effectType))
            };
        }

        /// <summary>Add a minimal tower to the store at (x, y) and register it as active.</summary>
        private int AddTowerAt(float x, float y)
        {
            int tid = RawTower(0, 0, TowerType.Basic, 10f, 3, 1f, 1, 50f);
            Store.PositionX[tid] = x;
            Store.PositionY[tid] = y;
            return tid;
        }

        // ========== Round 169 Direction 10 — Thorny Bramble (effectType=7) ==========

        // ========== Round 171 Direction 4 — Blighted Ground (effectType=8) ==========
        // Blighted Ground deals per-tick DoT AND applies armor+speed debuffs to enemies
        // standing in the zone. The debuffs are written to EnemyCurseArmorReduction /
        // EnemyCurseSpeedReduction (same SOA fields CurseAuraSystem writes to).

        [Fact]
        public void BlightedGround_AppliesArmorAndSpeedDebuffPerFrame()
        {
            var (sys, buff) = CreateSystem();

            // Spawn BlightedGround: 1.4 radius, 2 dmg/tick, 30% armor, 20% speed, 1s tick, 5s dur
            int zoneId = Store.AddCorpseEffect(
                x: 0f, y: 0f,
                effectType: 8,            // BlightedGround
                radius: 1.4f,
                duration: 5f,
                damagePerTick: 2f,
                slowAmount: 1f,
                tickInterval: 1f,
                armorReduction: 0.30f,    // 30% armor debuff
                speedReduction: 0.20f     // 20% speed debuff
            );
            Assert.True(zoneId >= 0);
            Assert.True(Store.CorpseEffectActive[zoneId]);

            // Enemy in range (distance 1.0 < 1.4)
            int enemyId = AddEnemyAt(1.0f, 0.0f, 100f);

            // Frame 1 (deltaTime small so no tick fires): continuous debuffs applied
            sys.Update(0.1f);
            Assert.Equal(0.30f, Store.EnemyCurseArmorReduction[enemyId]);
            Assert.Equal(0.20f, Store.EnemyCurseSpeedReduction[enemyId]);
        }

        // ========== Round 175 Direction 9 — Smokescreen (effectType=9) ==========
        // Smokescreen is a "control zone" that does NOT damage enemies. Instead it:
        //   - Marks towers in range as "in smoke" with a miss chance (consumed by TowerAttackSystem)
        //   - Boosts enemy move speed in the zone (multiplicative into EnemyTerrainMoveSpeedMult)
        // Unlike HallowedGround/ThornyBramble/BlightedGround, Smokescreen has no DoT and
        // no enemy debuff; it operates on towers in addition to enemies.

        [Fact]
        public void Smokescreen_OverlappingZones_UseMaxMissChance()
        {
            var (sys, buff) = CreateSystem();

            // Two overlapping smokescreens: 0.20 and 0.40. Tower should see 0.40 (max-merge).
            int zoneA = Store.AddCorpseEffect(
                x: 0f, y: 0f,
                effectType: 9,
                radius: 2.0f,
                duration: 4f,
                damagePerTick: 0f,
                slowAmount: 1f,
                tickInterval: 1f,
                missChance: 0.20f,
                enemySpeedBoost: 1.10f
            );
            int zoneB = Store.AddCorpseEffect(
                x: 0.5f, y: 0.5f,
                effectType: 9,
                radius: 2.0f,
                duration: 4f,
                damagePerTick: 0f,
                slowAmount: 1f,
                tickInterval: 1f,
                missChance: 0.40f,
                enemySpeedBoost: 1.10f
            );

            // Tower inside BOTH zones (distance ~0.7 from each)
            int tid = AddTowerAt(0.5f, 0.0f);
            sys.Update(0.1f);
            // max(0.20, 0.40) = 0.40
            Assert.Equal(0.40f, Store.TowerSmokeMissChance[tid]);
        }

        // ========== Round 183 Direction 8 — Scorched Earth (effectType=10) ==========
        // Scorched Earth is a DoT + tower vision-reduction zone. The DoT damage flows
        // through the existing CorpseEffectTickTimer path (same as Fire/Hallowed), and
        // the tower-side vision reduction flows through a NEW TowerVisionReduction[]
        // mirror field (set by ApplyScorchedEarthEffects, max-merge across overlapping
        // zones, consumed by TowerAttackSystem as a range multiplier). This block of
        // tests pins the per-frame behavior, the max-merge policy, the JSON config, the
        // out-of-range inertness, and the BeginFrame reset (R175 pattern).

        [Fact]
        public void ScorchedEarth_MaxMergesOverlappingZones()
        {
            // Two zones with different vision reductions: the LARGER one wins
            // (the same max-merge policy as Smokescreen's TowerSmokeMissChance —
            // overlapping scorched-earth zones should NOT compound into 100% blind).
            var (sys, buff) = CreateSystem();

            int zoneA = Store.AddCorpseEffect(
                x: 0f, y: 0f,
                effectType: 10,
                radius: 2.0f,
                duration: 8f,
                damagePerTick: 30f,
                slowAmount: 1f,
                tickInterval: 1f,
                damageType: 1,
                visionReduction: 0.3f  // smaller
            );
            int zoneB = Store.AddCorpseEffect(
                x: 0.5f, y: 0f,
                effectType: 10,
                radius: 2.0f,
                duration: 8f,
                damagePerTick: 30f,
                slowAmount: 1f,
                tickInterval: 1f,
                damageType: 1,
                visionReduction: 0.7f  // larger, in same coverage area
            );
            Assert.True(zoneA >= 0);
            Assert.True(zoneB >= 0);

            // Tower at (1, 0) — inside BOTH zones
            int tid = AddTowerAt(1.0f, 0.0f);

            sys.Update(0.1f);
            // Max(0.3, 0.7) = 0.7 — overlapping does not compound
            Assert.Equal(0.7f, Store.TowerVisionReduction[tid]);
        }

    }
}
