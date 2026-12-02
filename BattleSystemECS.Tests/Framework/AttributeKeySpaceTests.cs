using BattleSystemECS.Core;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class AttributeKeySpaceTests : BattleTestBase
    {
#if DEBUG
        [Fact]
        public void DirectEnemyDamageWriteIsCaughtByDebugSyncCheck()
        {
            int enemyId = Enemy(e => e.Damage = 7f);
            Store.UseComputedAttributes = true;
            Store.ApplyComputedAttributeModeAtFrameBoundary();
            Store.SyncComputedAttributeBases();

            // 绕过 SetEnemyAttackDamage 的直接写入不会标脏：Debug 构建同步时必须报错而非静默陈旧
            Store.EnemyDamage[enemyId] = 13f;
            Assert.Throws<System.InvalidOperationException>(() => Store.SyncComputedAttributeBases());
        }
#endif
    }
}
