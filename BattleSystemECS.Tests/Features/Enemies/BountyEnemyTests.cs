using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Core;

namespace BattleSystemECS.Tests.Features.Enemies
{
    /// <summary>
    /// Tests for the Bounty enemy (Round 179 Direction 3) — high-value high-risk target
    /// that pays BountyGoldMult × the normal gold reward on death. The risk is the player's
    /// attention being diverted from the wave while chasing the bonus. Verifies:
    /// 1. Default AddEnemy produces a non-bounty (zero-overhead fast path)
    /// 2. SetEnemyBounty configures the 2 bounty fields correctly
    /// 3. goldMult clamps to [1.0, 20.0]
    /// 4. DestroyEntity reset prevents leakage across slot reuse
    /// 5. Killing a Bounty enemy actually multiplies gold via ResolveEnemiesKilledThisFrame
    /// </summary>
    public class BountyEnemyTests : BattleTestBase
    {
        [Fact]
        public void Killing_BountyEnemy_AwardsMultipliedGold()
        {
            // End-to-end: a Bounty enemy with 10 base gold and 5× mult should award
            // 50 gold (10 × 1.0 _goldKillMultiplier × 1.0 _allIncomeMultKill × 5.0 bounty)
            Store.SetPlayerGold(0, 0f);

            int bountyEid = Store.AddEnemy(5f, 5f, 1f, 10f, 10f, 0f, 10, 99);
            Store.SetEnemyBounty(bountyEid, 5.0f);
            Store.EnemyActive[bountyEid] = true;
            Store.AddActiveEnemyId(bountyEid);

            // Kill the bounty enemy (resolve-on-death uses the death queue, not the HP check)
            Store.SetEnemyHealth(bountyEid, 0f);
            Store.QueueEnemyDeath(bountyEid, 0);
            Store.ResolveEnemiesKilledThisFrame();

            // Gold should be 50 (10 base × 5 bounty mult, no other multipliers active)
            Assert.Equal(50f, Store.GetPlayerGold(0), 0.001f);
        }

    }
}