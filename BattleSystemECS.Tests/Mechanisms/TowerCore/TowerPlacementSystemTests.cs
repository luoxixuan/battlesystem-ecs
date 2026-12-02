using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Mechanisms.TowerCore
{
    public class TowerPlacementSystemTests : BattleTestBase
    {
        /// <summary>
        /// 取基类懒加载的 Placement（复用同一个 Store/Renderer），然后把所有 per-type cap
        /// 置 0（0 = unlimited）。先触发 Placement 构造（会读取真实 JSON 配置），再清空 cap，
        /// 保持原“构造系统 → 清空 JSON 载入 cap”的顺序语义。
        /// 单元测试不依赖 tower_placement.json 里任何具体 cap 值；需要测试 cap
        /// 机制的用例会在该方法返回后显式写入自己的 cap。
        /// </summary>
        private TowerPlacementSystem MakeSystem()
        {
            var sys = Placement; // 触发懒加载，复用基类 Store/Renderer
            DisableTowerCaps();
            return sys;
        }

        // ─── Bug#31: PlaceTower 在 CreateEntity()==-1 时失败 ──────────────────

        // ─── 幽灵预览 (Ghost Placement) ────────────────────────────────────

        // ─── Build Queue (BuildPhase 预排多塔位) ────────────────────────────────

        [Fact] public void ProcessBuildQueue_DrainsInFifoOrder()
        {
            var sys = MakeSystem();
            // Grant gold for 3 placements
            Store.SetPlayerGold(0, 1000f);
            // Enqueue 3 distinct positions
            sys.EnqueueBuild(0, 0, 0, TowerType.Basic, 50f, 3, 1f, 50f);
            sys.EnqueueBuild(0, 1, 0, TowerType.Basic, 50f, 3, 1f, 50f);
            sys.EnqueueBuild(0, 2, 0, TowerType.Basic, 50f, 3, 1f, 50f);
            Assert.Equal(3, sys.GetBuildQueueCount(0));
            // Drain with default interval (0.2s) — 3 ticks of 0.2s each
            int drained1 = sys.ProcessBuildQueue(0, 0.2f);
            int drained2 = sys.ProcessBuildQueue(0, 0.2f);
            int drained3 = sys.ProcessBuildQueue(0, 0.2f);
            Assert.Equal(1, drained1);
            Assert.Equal(1, drained2);
            Assert.Equal(1, drained3);
            Assert.Equal(0, sys.GetBuildQueueCount(0));
            // 3 towers actually placed
            Assert.Equal(3, Store.ActiveTowerIds.Count);
            // Gold deducted for 3 placements (3 × 50 = 150)
            Assert.Equal(1000f - 150f, Store.GetPlayerGold(0));
        }

        [Fact] public void ProcessBuildQueue_SkipsInsufficientGold()
        {
            var sys = MakeSystem();
            // Not enough gold for even 1 placement (cost 50)
            Store.SetPlayerGold(0, 30f);
            sys.EnqueueBuild(0, 0, 0, TowerType.Basic, 50f, 3, 1f, 50f);
            // Drain — should skip the slot (no gold)
            int drained = sys.ProcessBuildQueue(0, 0.2f);
            Assert.Equal(0, drained);
            // The slot was skipped (count = 0 after CompactQueue)
            Assert.Equal(0, sys.GetBuildQueueCount(0));
            // No tower was placed
            Assert.Empty(Store.ActiveTowerIds);
            // Gold was NOT deducted (we pre-deducted only on success)
            Assert.Equal(30f, Store.GetPlayerGold(0));
        }

        // ─── Tile Occupancy Cache (Round 95 Direction 4) ────────────────────────
        // O(1) per-tile tower occupancy check. The cache should mirror the
        // active tower set: marked on PlaceTower, cleared on Sell/Destroy,
        // updated on RelocateTower.

        [Fact] public void RelocateTower_RejectsOccupiedDestination()
        {
            var sys = MakeSystem();
            Store.SetPlayerGold(0, 1000f);
            int a = sys.PlaceTower(0, 0, TowerType.Basic, 50f, 3, 1f, 50f);
            int b = sys.PlaceTower(3, 3, TowerType.Basic, 50f, 3, 1f, 50f);
            Assert.True(a >= 0 && b >= 0);
            // Try to move tower b onto tower a's tile — should fail
            float cost = sys.RelocateTower(b, 0, 0, 0);
            Assert.Equal(0f, cost);
            // Both tiles still occupied at their original spots
            Assert.True(Store.IsTileOccupied(0, 0));
            Assert.True(Store.IsTileOccupied(3, 3));
        }

        // ─── Direction 2: 玩家停用塔 (Player-Disabled Tower) ──────────────────

        // ─── Direction 2: Per-Type Placement Cap (Round 139) ─────────────────────
        // 纯代码机制测试：cap 值由测试代码写入 PlayerTowersOfTypeCap，不读取 tower_placement.json。
        // - PlaceTower rejects the N+1th tower of a capped type
        // - PlaceTower still works for other types even when one type is capped
        // - SellTower frees the per-type slot so a new one can be placed
        // - PlayerTowersOfType increments and decrements in lockstep with the entity count

        [Fact] public void PerTypeCap_BlocksExceedingTypeCount()
        {
            var sys = MakeSystem();
            // 代码注入 EMP cap = 3
            Store.PlayerTowersOfTypeCap[0 * ComponentStore.MAX_TOWER_TYPES + (int)TowerType.EMP] = 3;
            // Place 3 EMPs (cost-free, layout occupies (0,0)/(1,0)/(2,0))
            for (int i = 0; i < 3; i++)
            {
                int placed = sys.PlaceTower(i, 0, TowerType.EMP, 50f, 3, 1f, 50f);
                Assert.True(placed >= 0, $"EMP #{i + 1} should place");
            }
            // 4th EMP must be rejected
            int overflow = sys.PlaceTower(3, 0, TowerType.EMP, 50f, 3, 1f, 50f);
            Assert.Equal(-1, overflow);
            // Counter should be 3, not 4
            int empCount = Store.PlayerTowersOfType[0 * ComponentStore.MAX_TOWER_TYPES + (int)TowerType.EMP];
            Assert.Equal(3, empCount);
            // 3 active towers total
            Assert.Equal(3, Store.ActiveTowerIds.Count);
        }

    }
}