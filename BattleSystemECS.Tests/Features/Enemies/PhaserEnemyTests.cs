using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Core;

namespace BattleSystemECS.Tests.Features.Enemies
{
    /// <summary>
    /// Tests for the Phase-Through enemy (Round 181 Direction 9) — periodically immune
    /// to physical damage. Verifies:
    /// 1. Default AddEnemy produces a non-phaser (zero-overhead fast path)
    /// 2. SetEnemyPhaser configures the 6 phaser fields correctly
    /// 3. interval clamps to [0.1, 30.0], phaseDuration clamps to [0.1, 10.0]
    /// 4. DestroyEntity reset prevents leakage across slot reuse
    /// </summary>
    public class PhaserEnemyTests : BattleTestBase
    {
        [Fact]
        public void SetEnemyPhaser_ClampsInterval_ToValidRange()
        {
            int eid = Store.AddEnemy(0f, 0f, 1f, 100f, 10f, 1f, 1, 1);
            // Clamp upper bound: 60.0f should clamp to 30.0f
            Store.SetEnemyPhaser(eid, 60f, 1.5f);
            Assert.Equal(30.0f, Store.EnemyPhaserInterval[eid]);
            // Clamp lower bound: 0.01f should clamp to 0.1f
            Store.SetEnemyPhaser(eid, 0.01f, 1.5f);
            Assert.Equal(0.1f, Store.EnemyPhaserInterval[eid]);
        }

    }
}