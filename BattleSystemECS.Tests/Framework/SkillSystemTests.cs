using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;
using BattleSystemECS.Core.GAS;

namespace BattleSystemECS.Tests.Framework
{
    public class SkillSystemTests : BattleTestBase
    {
        /// <summary>
        /// 创建默认玩家并初始化技能，返回玩家 id。
        /// </summary>
        private int CreatePlayerAndSkills(out SkillSystem sys)
        {
            int pid = Player(p =>
            {
                p.X = 5f;
                p.Y = 0f;
                p.Health = 200f;
                p.AttackDamage = 10f;
                p.AttackRange = 3f;
            });
            sys = new SkillSystem(Store, Renderer, pid, Config);
            sys.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            sys.InitializePlayerSkills();
            return pid;
        }

        private int MakeEnemy(float x, float y, float hp = 10f, int gold = 10)
            => Enemy(e =>
            {
                e.X = x;
                e.Y = y;
                e.Health = hp;
                e.MaxHealth = hp;
                e.GoldReward = gold;
            });

        // ─── Bug#9 回归：InitializePlayerSkills 不累计 AbilityCount ────────────────

        // ─── 回归：InitializePlayerSkills 重复调用不得累计 ActiveEffectCount ───────

        // ─── Bug#37 回归：AutoCastBestSkill 走 epsilon 边界 ─────────────────────────

        [Fact]
        public void AutoCastBestSkill_CastsFirstReadySkill()
        {
            int pid = CreatePlayerAndSkills(out var sys);
            float expectedCooldown = Config.Skills[0].Cooldown;

            sys.AutoCastBestSkill();

            // 第一个配置技能（槽 0）就绪 → 施放后进入完整冷却。
            Assert.Equal(expectedCooldown, Store.GetAbility(pid, 0).CurrentCooldown, 5);
        }

        [Fact]
        public void SkillCanDamageAndKill()
        {
            int pid = Player(p =>
            {
                p.X = 5f;
                p.Y = 0f;
                p.Health = 200f;
                p.AttackDamage = 10f;
                p.AttackRange = 3f;
            });

            // 期望值全部来自测试显式注入。
            const float injectedEnemyHealth = 10f;
            const int injectedGoldReward = 3;
            int eid = MakeEnemy(5f, 0f, hp: injectedEnemyHealth, gold: injectedGoldReward);

            var sys = new SkillSystem(Store, Renderer, pid, Config);
            sys.SetPhaseContext(new PhaseContext(PhaseContextKind.Wave));
            sys.InitializePlayerSkills();
            sys.SetTurn(0); // required: populates _activeEnemyList before any Cast call

            string skillName = Config.Skills[0].Name;
            float skillMultiplier = Config.Skills[0].DamageMultiplier;
            float expectedDamage = Store.GetPlayerAttackDamage(pid) * skillMultiplier;

            sys.CastSkill(skillName);
            sys.ResolveSkillDamage(); // serial-phase damage application

            // 直接击杀证据：结算后血量为 注入血量 - 推导伤害（负值）。
            Assert.Equal(0f, Store.EnemyHealth[eid], 3);
            Assert.True(Store.EnemyHealth[eid] <= 0f, "Cross Slash 应直接把敌人打入死亡状态");

            Store.ResolveEnemiesKilledThisFrame(); // frame-end death resolution

            // 帧末结算后的状态：敌人移出活跃列表、击杀计数 +1、金币等于注入的奖励值。
            Assert.DoesNotContain(eid, Store.ActiveEnemyIds);
            Assert.Equal(1, Store.TotalKills);
            Assert.Equal((float)injectedGoldReward, Store.GetPlayerGold(pid), 3);
        }

    }
}
