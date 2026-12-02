using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Economy
{
    public class UpgradeSystemTests : BattleTestBase
    {
        private (GameConfig config, int playerId) CreateEnv()
        {
            int id = Store.CreateEntity();
            Store.PlayerMaxHealth[id] = 200f;
            Store.PlayerCurrentHealth[id] = 200f;
            Store.PlayerGold[id] = 0f;
            Store.PlayerUpgradeThreshold[id] = 100f;
            Store.PositionX[id] = 5f;
            Store.PositionY[id] = 0f;
            return (Config, id);
        }

        // ─── Bug#31: GetUpgradeBuffs 有默认值，不为空 ───────────────────────────

        // ─── Bug#31: Update 触发升级后玩家获得 buff ──────────────────────────────

        [Fact] public void Update_DoesNotGrantSameBuffTwice()
        {
            var (config, pid) = CreateEnv();
            var sys = new UpgradeSystem(Store, Renderer, pid, config, new TowerUpgradeSystem(Store, Renderer, config));

            // 足够的金币 + 足够的 threshold 差，确保两次 Upgrade 都触发
            Store.PlayerGold[pid] = 1000f;
            Store.PlayerUpgradeThreshold[pid] = 100f;

            sys.Update(); // 第一次升级
            var buffsAfterFirst = Store.GetPlayerBuffs(pid);
            Assert.True(buffsAfterFirst.Count > 0);
            string firstBuff = buffsAfterFirst[0];

            // Reset gold 以便第二次升级能再次触发（threshold 已涨到 150）
            Store.PlayerGold[pid] = 1000f; // gold >= threshold again
            sys.Update(); // 第二次升级

            // 同一个 buff 不会被加两次
            int countOfFirstBuff = 0;
            foreach (var b in Store.GetPlayerBuffs(pid))
                if (b == firstBuff) countOfFirstBuff++;
            Assert.Equal(1, countOfFirstBuff);
        }

        [Fact] public void Update_FailsWhenGoldBelowThreshold()
        {
            var (config, pid) = CreateEnv();
            var sys = new UpgradeSystem(Store, Renderer, pid, config, new TowerUpgradeSystem(Store, Renderer, config));

            Store.PlayerGold[pid] = 10f; // 远低于 threshold 100

            sys.Update();

            // 金币不足时 Update 后无 buff
            Assert.Empty(Store.GetPlayerBuffs(pid));
        }
    }
}
