using System;
using BattleSystemECS.Components;
using BattleSystemECS.Config;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Mechanisms.Combat
{
    public sealed class PlayerDamageAuthorityTests : BattleTestBase
    {
        private const int PlayerId = 0;

        private EnemyAISystem CreateAi(EventBus? bus = null)
        {
            var ability = new EnemyAbilitySystem(Store, Renderer, PlayerId, Config);
            return new EnemyAISystem(Store, Renderer, PlayerId, Config, ability, eventBus: bus);
        }

        [Fact]
        public void TowerThorns_DamageAppliedSourceIsEnemyNotPlayer()
        {
            int pid = Player(p =>
            {
                p.Health = 200f;
                p.X = 0f;
                p.Y = 0f;
            });
            Assert.Equal(PlayerId, pid);

            int eid = Enemy(e =>
            {
                e.X = 1f;
                e.Y = 0f;
                e.Health = 200f;
                e.Damage = 0f;
            });
            Store.EnemyThornsRatio[eid] = 0.5f;

            int tid = RawTower(0, 0, TowerType.Basic, damage: 40f, range: 5, speed: 10f);
            // Update 先 += deltaTime 再比 interval；0 起步 + Update(1f) 即可开火。
            Store.TowerLastAttackTime[tid] = 0f;

            float hpBefore = Store.PlayerCurrentHealth[pid];
            var attack = new TowerAttackSystem(Store, Renderer);
            Store.BeginFrame();
            RebuildGrid();
            attack.SetTurn(1);
            attack.Update(1f);

            Assert.True(Store.PlayerCurrentHealth[pid] < hpBefore);
            Assert.True(Store.ResourceResolver.Events.Count > 0);

            bool foundEnemySourced = false;
            for (int i = 0; i < Store.ResourceResolver.Events.Count; i++)
            {
                var evt = Store.ResourceResolver.Events.Get(i);
                if (evt.Type != GameplayEventType.DamageApplied) continue;
                if (evt.Target.Index != pid) continue;
                Assert.Equal(eid, evt.Source.Index);
                Assert.NotEqual(pid, evt.Source.Index);
                foundEnemySourced = true;
            }

            Assert.True(foundEnemySourced);
        }

    }
}
