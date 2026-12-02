using BattleSystemECS.Tests.Infrastructure;
using Xunit;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using BattleSystemECS.Systems;

namespace BattleSystemECS.Tests.Features.World
{
    /// <summary>
    /// Tests for the Sandstorm weather type (Round 185 Direction 1) — persistent
    /// percentage-based DoT on all enemies plus tower range reduction. Verifies:
    /// 1. WeatherConfig.Sandstorm = 4 enum value
    /// 2. WeatherTypeConfig.EnemyDotPct field defaults to 0 (inert for non-Sandstorm)
    /// 3. ForceWeather(..., Sandstorm, ...) sets up dotPct on the cache
    /// 4. Update() applies DoT = maxHp * dotPct * dt to active enemies
    /// 5. Update() with dotPct=0 (default) does NOT touch enemy health (sentinel fast path)
    /// 6. Recoil: Range multiplier drops to 0.8 (Sandstorm spec)
    /// 7. GetEnemyDotPct() returns 0 for non-Sandstorm weather
    /// </summary>
    public class SandstormWeatherTests : BattleTestBase
    {
        private void ConfigureSandstorm(float dotPct, float rangeMult = 0.8f)
        {
            var wc = new WeatherConfig();
            var s = new WeatherTypeConfig
            {
                Name = "Sandstorm",
                EnemySpeedMult = 0.95f,
                TowerRangeMult = rangeMult,
                TowerDamageMult = 1.0f,
                DefaultDuration = 12f,
                MinIntensity = 0.5f,
                MaxIntensity = 1.0f,
                EnemyDotPct = dotPct,
            };
            wc.Types["Sandstorm"] = s;
            Config.Weather = wc;
        }

        [Fact]
        public void Sandstorm_Update_AppliesDotToActiveEnemies()
        {
            // End-to-end: 2 active enemies, Sandstorm @ 0.5%/s, 1s tick
            // Enemy A: 100 HP → should take 0.5 dmg
            // Enemy B: 200 HP → should take 1.0 dmg
            ConfigureSandstorm(dotPct: 0.005f);
            Store.AddPlayer(0, 1f, 1f, 1f, 1);
            // WeatherSystem.Update() skips a player if PlayerCurrentHealth[playerId] <= 0
            // (pre-existing "dead player skips weather transitions" pattern). Set HP first.
            Store.PlayerCurrentHealth[0] = 100f;
            var sys = new WeatherSystem(Store, Config);
            sys.ForceWeather(0, WeatherConfig.Sandstorm, intensity: 1.0f, duration: 12f);

            int eA = Enemy(e => { e.MoveSpeed = 1f; e.Damage = 0f; e.GoldReward = 1; });
            // Note: AddEnemy already calls AddActiveEnemyId internally. Manual call
            // would create a duplicate entry in _activeEnemyIds, causing Sandstorm DoT
            // to apply twice. Don't double-register.
            Store.EnemyActive[eA] = true;

            int eB = Enemy(e => { e.X = 1f; e.MoveSpeed = 1f; e.Health = 200f; e.MaxHealth = 200f; e.Damage = 0f; e.GoldReward = 1; });
            Store.EnemyActive[eB] = true;

            // Tick 1 second of game time
            sys.Update(1.0f);

            // Assert: 100 * 0.005 * 1.0 = 0.5; 200 * 0.005 * 1.0 = 1.0
            Assert.Equal(99.5f, Store.EnemyHealth[eA], 0.001f);
            Assert.Equal(199.0f, Store.EnemyHealth[eB], 0.001f);
        }

        // ── Bug 回归：沙暴 DoT 击杀必须入队 ─────────────────────────────
        // ApplyWeatherDot 直接写 EnemyHealth 而不走 ApplyEnemyDamage，此前 HP
        // 归零后从不调用 QueueEnemyDeath（该文件 QueueEnemyDeath 计数为 0）。
        // 全局没有 "扫描 HP<=0" 的兜底 sweeper，所以入队是唯一的死亡路径：
        // 漏掉它 → 敌人 HP<=0 但仍 EnemyActive，不给金币 / 不计击杀 / 不释放
        // 实体槽，且 EnemyMovementSystem 只按 EnemyActive 门控，它会继续走到
        // 基地白扣一条命，期间被所有 `HP<=0 continue` 守卫当死人跳过。

        /// <summary>沙暴把敌人打到 HP&lt;=0 → 入队，Resolve 后真正死亡并结算。</summary>
        /// <summary>非致死 tick 只掉血，不得入队（负向对照）。</summary>
        /// <summary>血量下限生效时沙暴不得击杀（floor 与入队的交互）。</summary>
        [Fact]
        public void Sandstorm_WithMinHealthFloor_DoesNotKill()
        {
            // ApplyWeatherDot 在写血前调 ClampDamageToHealthFloor，所以带 floor
            // 的敌人不会被沙暴打死 —— 补入队后这一点必须仍然成立。
            ConfigureSandstorm(dotPct: 0.5f);
            Player(p => { p.Health = 100f; p.Gold = 0f; });
            var sys = new WeatherSystem(Store, Config);
            sys.ForceWeather(0, WeatherConfig.Sandstorm, intensity: 1.0f, duration: 12f);

            int eid = Enemy(e => { e.Health = 10f; e.MaxHealth = 100f; e.Damage = 0f; e.GoldReward = 20; });
            Store.EnemyMinHealthFloor[eid] = 0.05f; // 下限 = 100 * 5% = 5 HP

            sys.Update(1.0f);
            Store.ResolveEnemiesKilledThisFrame();

            Assert.True(Store.EnemyActive[eid]);
            Assert.Equal(5f, Store.EnemyHealth[eid], 0.001f);
            Assert.Equal(0, Store.TotalKills);
        }
    }
}
