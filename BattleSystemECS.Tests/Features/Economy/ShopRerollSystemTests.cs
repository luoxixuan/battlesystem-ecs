using BattleSystemECS.Tests.Infrastructure;
using System;
using Xunit;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.Economy
{
    public class ShopRerollSystemTests : BattleTestBase
    {
        private (GameConfig config, int playerId) CreateEnv()
        {
            int id = Store.CreateEntity();
            Store.PlayerMaxHealth[id] = 200f;
            Store.PlayerCurrentHealth[id] = 200f;
            Store.PlayerGold[id] = 1000f;
            Store.PositionX[id] = 5f;
            Store.PositionY[id] = 0f;
            return (Config, id);
        }

        /// <summary>GetOffer 结构契约：有效 offer 必须能映射回注入配置池；无效 offer 的 typeId 必须为 0。</summary>
        private static void AssertOfferConsistentWithConfig(ShopOffer offer, GameConfig config)
        {
            if (!offer.IsValid)
            {
                Assert.Equal(0, offer.TypeId);
                return;
            }
            Assert.InRange(offer.RarityTier, 0, 2);
            if (offer.IsTower)
            {
                Assert.Contains(config.TowerTypes, t => (int)t.Type == offer.TypeId);
            }
            else
            {
                Assert.InRange(offer.TypeId, 1, config.Skills.Count);
            }
        }

        [Fact]
        public void RerollOffers_CostEscalatesAlongCurve()
        {
            var (config, pid) = CreateEnv();
            var sys = new ShopRerollSystem(Store, Renderer, config, pid, seed: 42);

            // Override cost curve to known values
            config.ShopReroll.CostCurve = new float[] { 10f, 25f, 50f, 100f };

            sys.OnEnterBuildPhase();
            float start = Store.GetPlayerGold(pid);

            Assert.True(sys.RerollOffers());
            Assert.Equal(start - 10f, Store.GetPlayerGold(pid), 1);

            Assert.True(sys.RerollOffers());
            Assert.Equal(start - 10f - 25f, Store.GetPlayerGold(pid), 1);

            Assert.True(sys.RerollOffers());
            Assert.Equal(start - 10f - 25f - 50f, Store.GetPlayerGold(pid), 1);
        }

        [Fact]
        public void PityCounters_NeverExceedThreshold()
        {
            var (config, pid) = CreateEnv();
            var sys = new ShopRerollSystem(Store, Renderer, config, pid, seed: 7);

            sys.OnEnterBuildPhase();
            // Pity counters after initial rolls — must be within bounds
            Assert.InRange(Store.PlayerShopPityRare[pid], 0, config.ShopReroll.PityRareThreshold);
            Assert.InRange(Store.PlayerShopPityEpic[pid], 0, config.ShopReroll.PityEpicThreshold);

            // Reroll several times with a cheap cost curve.
            config.ShopReroll.CostCurve = new float[] { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
            for (int i = 0; i < 8; i++)
            {
                if (!sys.RerollOffers()) break;
            }
            // After many rerolls, pity should still be bounded (forced Rare/Epic resets it)
            Assert.InRange(Store.PlayerShopPityRare[pid], 0, config.ShopReroll.PityRareThreshold);
            Assert.InRange(Store.PlayerShopPityEpic[pid], 0, config.ShopReroll.PityEpicThreshold);
        }

    }
}