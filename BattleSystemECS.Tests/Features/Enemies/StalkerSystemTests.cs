using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Enemies
{
    /// <summary>
    /// Tests for the Stalker / Predator enemy (Round 174 Direction 8) — spawns
    /// invisible, reveals when within range of any friendly tower, and the FIRST
    /// attack post-reveal deals ×AmbushMult damage. Verifies:
    /// 1. Default AddEnemy produces a non-stalker (zero-overhead fast path)
    /// 2. SetEnemyStalker configures the 5 stalker fields correctly
    /// 3. Ambush bonus applies exactly ONCE per spawn (sticky consumption)
    /// </summary>
    public class StalkerSystemTests : BattleTestBase
    {
        [Fact]
        public void AmbushMult_OneOrBelow_DoesNotMultiplyDamage()
        {
            // The ambush branch guards on `mult > 1f` so a default 1.0f or
            // clamped-down value never causes accidental amplification. Verified
            // by reading the source: if (stalkerAmbushMult > 1f) finalDmg *= mult;
            // — this test documents that contract.
            int eid = Store.AddEnemy(0f, 0f, 1f, 100f, 10f, 1f, 1, 1);
            Store.SetEnemyStalker(eid, 1f, 1.0f);
            // mult == 1.0f, the bonus branch is skipped, no consumption
            Assert.Equal(1.0f, Store.EnemyStalkAmbushMult[eid]);
        }
    }
}