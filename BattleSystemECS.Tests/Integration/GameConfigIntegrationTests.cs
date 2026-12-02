using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using BattleSystemECS.Tests.Infrastructure;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Integration
{
    /// <summary>
    /// 集成层：读取真实 game_config.json 作为输入，但只断言结构自洽与相对关系
    /// （引用存在、唯一性、字段范围），不钉住任何具体配置值。
    /// 渲染器与实体存储复用 <see cref="BattleTestBase"/> 的 Renderer / Store。
    /// </summary>
    public class GameConfigIntegrationTests : BattleTestBase
    {

        [Fact]
        public void AllMonsterNames_AreUnique()
        {
            var config = GameConfigLoader.LoadConfig(Renderer);
            var duplicates = config.MonsterTypes
                .Select(m => m.Name)
                .GroupBy(x => x)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();

            Assert.Empty(duplicates);
        }

        [Fact]
        public void SpawnEnemies_AllMonsterTypes_MatchesConfigCount()
        {
            var config = GameConfigLoader.LoadConfig(Renderer);

            int playerId = Store.CreateEntity();
            Store.PlayerMaxHealth[playerId] = 200f;
            Store.PlayerCurrentHealth[playerId] = 200f;
            Store.SetPlayerGold(playerId, 9999f);

            var random = new Random(777);

            foreach (var monsterType in config.MonsterTypes)
            {
                for (int i = 0; i < 5; i++)
                {
                    float x = random.Next(0, 10);
                    float y = random.Next(1, 20);
                    int id = Store.AddEnemy(
                        x, y,
                        monsterType.MoveSpeed,
                        monsterType.Health,
                        monsterType.MaxHealth,
                        monsterType.Damage,
                        (int)monsterType.AttackRange,
                        (int)monsterType.AttackInterval
                    );
                    Store.SetEntityName(id, $"{monsterType.Type}_{i}");
                    Store.SetEnemyAIAction(id, "");
                }
            }

            // 期望值完全由读取到的配置推导，不钉住 200 之类的固定数量
            Assert.Equal(config.MonsterTypes.Count * 5, Store.GetActiveEnemyCount());
        }

        // ── 死配置接线：SkillDefs 共享技能表 + PositionalDamage 段 ──

    }
}
