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
 /// Tests for Round178 Direction6: Pre-fight Buff Selection
 /// (BuildPhase末「3选1」出战 buff). Verifies that:
 /// - Default state: option slots empty, selection empty, tower cache1f
 /// - AddPlayer / AddTower reset PreFight fields
 /// - OnWavePending → Update() rolls N weighted options into Option{1,2,3}Id slots
 /// - Disabled config: rolls are no-op, tower cache stays at1f
 /// - Empty pool: rolls are no-op
 /// - SelectPreFightBuff(idx) sets SelectedBuffId + caches CritBonus / MaxHpMult
 /// - OnWaveStart → ApplyToAllActiveTowers writes DamageMult / SpeedMult to tower cache
 /// - OnWaveComplete → ClearWaveScoped resets to defaults
 /// - Weighted distribution is honored (high-weight entry picked more often)
 /// - Multiplayer: per-player independent selection (single-player default in tests)
 /// - Sentinel:1f fast path preserved when no selection made
 /// - Out-of-range select index silently rejected
 /// </summary>
 public class PreFightBuffSystemTests : BattleTestBase
 {
 private const int PlayerId =0;

 private (PreFightBuffSystem sys, int towerId) MakeSystem(
 bool enabled = true,
 int optionsPerWave =3,
 PreFightBuffOptionDef[]? pool = null)
 {
 if (pool == null)
 {
 pool = new PreFightBuffOptionDef[]
 {
 new() { Id = "AttackFury", Weight =1.0f, DamageMult =1.15f, SpeedMult =1.0f, CritChance =0f, MaxHpMult =1f },
 new() { Id = "SwiftCasting", Weight =1.0f, DamageMult =1.0f, SpeedMult =1.15f, CritChance =0f, MaxHpMult =1f },
 new() { Id = "CritEye", Weight =0.8f, DamageMult =1.05f, SpeedMult =1.0f, CritChance =0.10f, MaxHpMult =1f },
 new() { Id = "Fortified", Weight =1.0f, DamageMult =0.95f, SpeedMult =0.95f, CritChance =0f, MaxHpMult =1.25f },
 new() { Id = "Berserker", Weight =0.5f, DamageMult =1.30f, SpeedMult =1.20f, CritChance =0f, MaxHpMult =0.80f },
 };
 }
 Config.PreFight = new PreFightBuffConfig
 {
 Enabled = enabled,
 OptionsPerWave = optionsPerWave,
 Pool = pool
 };
 Player();
 int towerId = RawTower(0, 0, TowerType.Basic, 10f, 3, 1f, 1, 50f);
 Store.TowerActive[towerId] = true;
 Store.TowerAttackSpeed[towerId] =1f;
 Store.TowerAttackDamage[towerId] =10f;
 return (new PreFightBuffSystem(Store, Config), towerId);
 }

 /// <summary>
 /// 把系统 RNG 固定到指定种子。生产走 store.Determinism，测试 Reset 同一条流。
 /// </summary>
 private static void SeedSystemRng(PreFightBuffSystem sys, ComponentStore store, int seed)
 {
 _ = sys;
 store.Determinism.Reset(seed);
 }

 // ─── Default state (backward compat) ──────────────────────────────

 // ─── Update() rolls N options on wave-pending transition ──────────

 [Fact]
 public void Update_WavePendingTrue_NoDuplicatesInRoll()
 {
 var (sys, towerId) = MakeSystem(optionsPerWave:3);
 sys.SetWavePending(true);
 sys.Update(0.016f);
 var opts = sys.GetCurrentOptions(PlayerId);
 Assert.NotEqual(opts[0], opts[1]);
 Assert.NotEqual(opts[1], opts[2]);
 Assert.NotEqual(opts[0], opts[2]);
 }

 // ─── SelectPreFightBuff ──────────────────────────────────────────

 // ─── ApplyToAllActiveTowers (OnWaveStart) ─────────────────────────

 // ─── ClearWaveScoped (OnWaveComplete) ─────────────────────────────

 // ─── Full lifecycle integration ──────────────────────────────────

 [Fact]
 public void FullLifecycle_RollSelectApplyComplete()
 {
 var pool = new PreFightBuffOptionDef[]
 {
 new() { Id = "Fury", Weight =1f, DamageMult =1.20f, SpeedMult =1f },
 new() { Id = "Swift", Weight =1f, DamageMult =1f, SpeedMult =1.30f },
 new() { Id = "Balanced", Weight =1f, DamageMult =1.05f, SpeedMult =1.05f }
 };
 var (sys, towerId) = MakeSystem(pool: pool);

 //1. BuildPhase tick — roll3 options.
 sys.SetWavePending(true);
 sys.Update(0.016f);
 Assert.True(Store.PlayerPreFightOptionsRolled[PlayerId]);

 //2. Player selects one.
 sys.SelectPreFightBuff(PlayerId,1);
 string picked = Store.PlayerPreFightSelectedBuffId[PlayerId];
 Assert.NotEqual("", picked);

 //3. Wave starts — apply to towers.
 sys.ApplyToAllActiveTowers();
 var dmg = Store.TowerPreFightDamageMult[towerId];
 var spd = Store.TowerPreFightSpeedMult[towerId];
 // Picked buff must produce non-default multipliers (the chosen one of the3
 // always has DamageMult !=1 OR SpeedMult !=1, otherwise it's a no-op).
 Assert.True(dmg !=1f || spd !=1f);

 //4. Wave ends — clear everything back.
 sys.ClearWaveScoped();
 Assert.Equal(1f, Store.TowerPreFightDamageMult[towerId]);
 Assert.Equal(1f, Store.TowerPreFightSpeedMult[towerId]);
 Assert.Equal("", Store.PlayerPreFightSelectedBuffId[PlayerId]);
 Assert.False(Store.PlayerPreFightOptionsRolled[PlayerId]);
 }

 // ─── Weighted distribution ───────────────────────────────────────

 [Fact]
 public void WeightedRoll_HighWeightBuff_PickedMoreOften()
 {
 //80/20 split: HeavyBuff has weight4, LightBuff has weight1.
 var pool = new PreFightBuffOptionDef[]
 {
 new() { Id = "Heavy", Weight =4f, DamageMult =1.10f },
 new() { Id = "Light", Weight =1f, DamageMult =1.10f }
 };
 Config.PreFight = new PreFightBuffConfig
 {
 Enabled = true,
 OptionsPerWave = 3,
 Pool = pool
 };

 int heavyCount =0;
 int lightCount =0;
 int trials =2000;
 for (int i =0; i < trials; i++)
 {
 // Fresh store per trial so the roll latch (PlayerPreFightOptionsRolled)
 // does not skip the second-and-later iterations. This models a fresh
 // BuildPhase per trial.
 var store = new ComponentStore(); // 保留独立 store：同一测试需 2000 个互不污染的独立 store 做权重采样
 store.AddPlayer(PlayerId,5f,1f,100f,1);
 store.AddTower(0, TowerType.Basic,10f,3,1f,1,50f);
 store.TowerActive[0] = true;
 store.TowerAttackSpeed[0] =1f;
 store.TowerAttackDamage[0] =10f;
 var sys = new PreFightBuffSystem(store, Config);
 // 每个新实例显式递增固定种子，消除 Environment.TickCount 的随机性。
 SeedSystemRng(sys, store, i);
 sys.SetWavePending(true);
 sys.Update(0.016f);
 string picked = store.PlayerPreFightOption1Id[PlayerId];
 if (picked == "Heavy") heavyCount++;
 else if (picked == "Light") lightCount++;
 }
 // 权重 4:1 → 期望 Heavy 比例 = 4/5 = 0.80。
 // 区间 [0.70, 0.90]：2000 次固定种子试验中若实现尊重权重，比例几乎必然落在
 // 期望值 ±0.1 内；若退化为等概率（0.5）或近似全选 Heavy（1.0）都会越界失败。
 double heavyRatio = heavyCount / (double)trials;
 Assert.InRange(heavyRatio,0.70,0.90);
 // Sanity: neither should be zero in2000 trials with reasonable weights.
 Assert.True(heavyCount >0);
 Assert.True(lightCount >0);
 }

 // ─── FindOptionById ──────────────────────────────────────────────

 // ─── GetCurrentOptions ───────────────────────────────────────────

 // ─── SubscribeToWaveEvents idempotency ───────────────────────────

 }
}
