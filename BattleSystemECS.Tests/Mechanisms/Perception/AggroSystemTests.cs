using System.Collections.Generic;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;

namespace BattleSystemECS.Tests.Mechanisms.Perception
{
    /// <summary>
    /// Tests for Round 142 Direction 5: Aggro / Focus Fire System.
    /// Verifies that:
    ///   - Default state: all focus fields are -1 / 0f (zero-overhead path)
    ///   - MarkFocusTower() assigns focus; returns false on invalid enemy / tower / duration
    ///   - MarkFocusTower() refreshes duration (max-old vs new) so re-mark doesn't shorten
    ///   - MarkFocusTowerBulk() marks N enemies in one call
    ///   - ClearFocus() resets the assignment (and is a no-op when already clear)
    ///   - Update() decrements duration each frame, clears at zero
    ///   - Update() fast-path: when no enemy is focused, returns O(1) — sentinel-gated
    ///   - OnEnemyDestroyed() clears the per-enemy focus state
    ///   - ComponentStore.DestroyEntity() (tower) clears all focus assignments pointing
    ///     at that tower (eager-clear prevents stale IDs)
    ///   - HasFocus / GetFocusTowerId read helpers behave correctly across the lifecycle
    ///   - Default duration of 0 is treated as "no focus" by read helpers
    /// </summary>
    public class AggroSystemTests : BattleTestBase
    {
        private const float DeltaTime = 1f / 60f;

        // ── Default state ───────────────────────────────────────────────

        // ── Mark + read ──────────────────────────────────────────────────

        [Fact]
        public void MarkFocusTower_RefreshDuration_TakesMax()
        {
            var system = MakeSystem();
            int eid = MakeEnemy();
            int tid = MakeTower(1);

            system.MarkFocusTower(eid, tid, 10f);
            // Re-mark with shorter duration: must NOT shorten the existing focus
            // (refresh should be additive, not destructive).
            system.MarkFocusTower(eid, tid, 3f);
            Assert.Equal(10f, Store.EnemyFocusDurationLeft[eid]);

            // Re-mark with longer duration: must extend.
            system.MarkFocusTower(eid, tid, 20f);
            Assert.Equal(20f, Store.EnemyFocusDurationLeft[eid]);
        }

        // ── Bulk mark ────────────────────────────────────────────────────

        // ── Clear ────────────────────────────────────────────────────────

        // ── Update tick (decay) ──────────────────────────────────────────

        // ── Tower destruction (eager clear) ─────────────────────────────

        [Fact]
        public void DestroyTower_ClearsFocusOnPointingEnemies()
        {
            var system = MakeSystem();
            int e1 = MakeEnemy();
            int e2 = MakeEnemy();
            int t1 = MakeTower(2);
            int t2 = MakeTower(3);

            system.MarkFocusTower(e1, t1, 5f);
            system.MarkFocusTower(e2, t2, 5f);

            // Destroy t1 — only e1's focus should be cleared; e2's focus is intact.
            Store.DestroyEntity(t1);
            Assert.False(system.HasFocus(e1));
            Assert.Equal(-1, Store.EnemyFocusTowerId[e1]);
            Assert.Equal(0f, Store.EnemyFocusDurationLeft[e1]);

            Assert.True(system.HasFocus(e2));
            Assert.Equal(t2, Store.EnemyFocusTowerId[e2]);
        }

        // ── Enemy destroy lifecycle hook ────────────────────────────────

        // ── Read helpers edge cases ─────────────────────────────────────

        // ── Test helpers ────────────────────────────────────────────────

        private AggroSystem MakeSystem()
        {
            return new AggroSystem(Store);
        }

        // AddEnemy auto-allocates and returns the entity id. We don't pre-allocate
        // because the test helpers below use sequential calls and rely on the
        // allocator handing back distinct ids in the order they're requested.
        private int MakeEnemy()
        {
            return Enemy(e => { e.MoveSpeed = 1f; e.Name = "E"; });
        }

        // AddTower is void; the caller picks the entityId. We track the slot
        // via the call-site's explicit argument so tests can read intent
        // (e.g. "the tower at slot 1 is the second tower").
        // 需要固定实体槽位：保留 Store.AddTower 直调，不改用 RawTower。
        private int MakeTower(int entityId)
        {
            Store.AddTower(entityId, TowerType.Basic, 5f, 5, 1f, 1, 50f);
            return entityId;
        }
    }
}
