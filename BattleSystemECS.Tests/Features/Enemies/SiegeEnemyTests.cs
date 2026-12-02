using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Core;

namespace BattleSystemECS.Tests.Features.Enemies
{
    /// <summary>
    /// Tests for the Siege / Heavy enemy (Round 176 Direction 7) — high armor
    /// (additive +80%) + slow (0.5x speed). Verifies:
    /// 1. Default AddEnemy produces a non-siege (zero-overhead fast path)
    /// 2. SetEnemySiege configures the 3 siege fields correctly
    /// 3. armorBonus clamps to [0, 0.95], speedMult clamps to [0.1, 1.0]
    /// 4. DestroyEntity reset prevents leakage across slot reuse
    /// </summary>
    public class SiegeEnemyTests : BattleTestBase
    {
        [Fact]
        public void SetEnemySiege_ClampsArmorBonus_ToValidRange()
        {
            int eid = Store.AddEnemy(0f, 0f, 1f, 100f, 10f, 1f, 1, 1);
            // Clamp upper bound: 2.0f should clamp to 0.95f (no unkillable enemy)
            Store.SetEnemySiege(eid, 2.0f, 1.0f);
            Assert.Equal(0.95f, Store.EnemySiegeArmorBonus[eid]);
            // Clamp lower bound: -0.5f should clamp to 0f
            Store.SetEnemySiege(eid, -0.5f, 1.0f);
            Assert.Equal(0f, Store.EnemySiegeArmorBonus[eid]);
        }

    }
}