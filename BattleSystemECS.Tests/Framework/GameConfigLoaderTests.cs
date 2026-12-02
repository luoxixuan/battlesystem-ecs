using System;
using Xunit;
using BattleSystemECS.Tests.Infrastructure;
using BattleSystemECS.Config;

namespace BattleSystemECS.Tests.Framework
{
    public class GameConfigLoaderTests : BattleTestBase
    {
        // 命名为 LoadDefaultConfig 而非 Config：基类的 Config 是空 GameConfig，
        // 本类测试的是 GameConfigLoader 从真实 JSON 读出的默认配置，二者语义不同。
        private GameConfig LoadDefaultConfig() => GameConfigLoader.GetDefaultConfig();

        // ── 两个几乎相同的“默认配置字段必须为正”的 [Fact] 合并为 [Theory]。
        // ── 四个“默认配置集合必须非空”的 [Fact] 合并为 [Theory]。
        // ── 死配置接线：PositionalDamage / SkillDefs 解析（注入 JSON 驱动）──

        [Fact]
        public void ParseSkillDefsArrayJson_DedupsByName_AndLoadsModifiers()
        {
            var config = new GameConfig();
            const string json = "[{\"Name\":\"Cross Slash\",\"AreaShape\":\"cross\",\"Cooldown\":5,\"DamageMultiplier\":4,\"AutoCast\":false,\"Modifiers\":[{\"Name\":\"CrossSlashDamage\",\"Type\":\"Damage\",\"Duration\":0,\"StackingType\":\"None\",\"StackLimitCount\":0,\"Value\":40,\"EffectTag\":\"Normal\"}]},{\"Name\":\"cross slash\",\"Cooldown\":9},{\"Name\":\"Poison Nova\",\"AreaShape\":\"circle\",\"DotDuration\":5,\"DotTickInterval\":1,\"DotDamagePerTick\":8}]";
            int added = GameConfigLoader.ParseSkillDefsArrayJson(config, json);
            // 第二条与第一条同名（忽略大小写）→ 去重跳过
            Assert.Equal(2, added);
            Assert.Equal(2, config.SkillDefs.Count);

            var cross = config.SkillDefs[0];
            Assert.Equal("cross", cross.AreaShape);
            Assert.Equal(5f, cross.Cooldown);
            Assert.Single(cross.Modifiers);
            Assert.Equal("Damage", cross.Modifiers[0].Type);
            Assert.Equal(40f, cross.Modifiers[0].Value);

            // ConeAngleDegrees 键缺失 → 保持 SkillConfig 代码默认（与 new SkillConfig() 一致，不钉字面量）
            Assert.Equal(new SkillConfig().ConeAngleDegrees, config.SkillDefs[1].ConeAngleDegrees);
        }
    }
}
