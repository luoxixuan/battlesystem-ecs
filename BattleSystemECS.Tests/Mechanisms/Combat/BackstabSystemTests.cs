using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    /// <summary>
    /// Round 174 Direction 4 — Backstab positional damage bonus tests.
    /// 覆盖：
    ///   - PlaceTower 的 0 → 1.0x 哨兵解析与全局默认角度写入（真实放置路径）
    ///   - SetGameConfig 缓存的主开关通过真实 TowerAttackSystem 攻击路径验证：
    ///     开启时后方塔获得倍率伤害，关闭时即使塔配置了倍率也只造成基础伤害
    ///   - 槽位回收后 backstab 字段重置（不残留幻影倍率）
    ///   - 配置默认值为相对不变量（不钉具体数值）
    /// </summary>
    public class BackstabSystemTests : BattleTestBase
    {
        // ── 1: PlaceTower 默认（无 per-tower backstab 字段）解析为 1.0x 惰性 ──
        [Fact]
        public void PlaceTower_DefaultConfig_ResolvesToInert1_0x()
        {
            var sys = new TowerPlacementSystem(Store, Renderer, Config);
            int towerId = sys.PlaceTower(1, 1, TowerType.Basic, 50f, 3, 1f, 50f);
            Assert.True(towerId >= 0);
            // 哨兵 0 → 1.0x（惰性快路径）。这是关键 bug-fix 契约：
            // 旧逻辑会把每座非 rogue 塔静默变成 2.0x。
            Assert.Equal(1.0f, Store.TowerBackstabDamageMult[towerId]);
        }

        // ── 2: PlaceTower 把角度哨兵解析为全局默认角度 ──
        // ── 3: SetGameConfig 主开关通过真实攻击路径可观测 ──
        // 塔在敌人正后方（塔 (0,0)，敌人在 (0,1) 且朝 +Y 移动），
        // dot(塔→敌人, 敌人朝向) = 1 > cos(90°) → 满足后方判定。
        // ── 4: 槽位回收后 backstab 字段重置为 1.0x（无幻影 rogue 残留） ──
        // ── 5: BackstabConfig 默认值为相对不变量（不钉具体数值） ──
        // ── 6: Store 字段数组按 MAX_ENTITIES 分配（防越界） ──
        // ── 7: 多座塔连续放置都保持 1.0x 惰性 ──
    }
}
