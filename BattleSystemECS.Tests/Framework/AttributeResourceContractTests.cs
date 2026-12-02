using System;
using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Config;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class AttributeResourceContractTests
    {
        private static readonly AttributeKey Damage = new AttributeKey(8);
        private static ModifierDefinition Mod(AttributeModifierOp op, float value, int priority = 0, SnapshotPolicy snapshot = SnapshotPolicy.ReevaluateOnRead)
            => new ModifierDefinition(Damage, op, value, priority, snapshot: snapshot);

        [Fact] public void Aggregator_TiePriorityUsesApplicationSequence()
        { var a = new AttributeAggregator(); a.SetBase(1, Damage, 10f); a.AddModifier(1, Mod(AttributeModifierOp.Override, 2f)); a.AddModifier(1, Mod(AttributeModifierOp.Override, 7f)); Assert.Equal(7f, a.GetComputed(1, Damage)); }
        [Fact] public void ResourceResolver_ClampsHealthAndMaxHealthRules()
        { using (var s = new ComponentStore()) { s.PlayerMaxHealth[0] = 100f; s.PlayerCurrentHealth[0] = 40f; Assert.Equal(60f, s.ResourceResolver.Heal(0, 100f)); s.ResourceResolver.SetMaxHealth(0, 25f); Assert.Equal(25f, s.PlayerCurrentHealth[0]); s.ResourceResolver.SetMaxHealth(0, 80f); Assert.Equal(25f, s.PlayerCurrentHealth[0]); } }
        [Fact]
        public void ComputedMode_OnlyChangesAtFrameBoundary()
        {
            using (var s = new ComponentStore())
            {
                s.AddPlayer(0, 5f, 1f, 10f, 1);
                s.SetPlayerAttackDamage(0, 10f);
                s.AddAttributeModifier(0, new ModifierDefinition(new AttributeKey(0), AttributeModifierOp.Percent, 1f));
                s.UseComputedAttributes = true;
                Assert.Equal(10f, s.GetPlayerAttackDamageProjection(0));
                var scheduler = new FrameScheduler(s, new GameConfig());
                scheduler.Phase = GameState.BuildPhase;
                // Bug 回归：帧边界测试必须使用已验证并封存的生产调度图。
                scheduler.SealGraphComposition();
                scheduler.Tick(0f, 0);
                Assert.Equal(20f, s.GetPlayerAttackDamageProjection(0));
                s.UseComputedAttributes = false;
                Assert.Equal(20f, s.GetPlayerAttackDamageProjection(0));
                scheduler.Tick(0f, 1);
                Assert.Equal(10f, s.GetPlayerAttackDamageProjection(0));
                s.UseComputedAttributes = true;
                scheduler.Tick(0f, 2);
                Assert.Equal(20f, s.GetPlayerAttackDamageProjection(0));
            }
        }

    }
}
