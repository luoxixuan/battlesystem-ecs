using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    /// <summary>
    /// P5 守卫：GAS / 伤害 / 技能 / 生成生产路径禁止 Rng.Shared 与无种子 new Random()。
    /// </summary>
    public sealed class SimulationRngGuardTests
    {
        private static string RepoRoot =>
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

        private static readonly Regex SharedRng = new Regex(@"\bRng\.Shared\b", RegexOptions.CultureInvariant);
        private static readonly Regex UnseededRandom = new Regex(@"new\s+Random\s*\(\s*\)", RegexOptions.CultureInvariant);

        private static IEnumerable<string> EnumerateGuardedFiles()
        {
            string gas = Path.Combine(RepoRoot, "Core", "GAS");
            foreach (string file in Directory.GetFiles(gas, "*.cs"))
                yield return file;

            string[] systems =
            {
                "EchoCloneSystem.cs",
                "SkillSystem.cs",
                "UpgradeSystem.cs",
                "WeatherSystem.cs",
                "EnemyFissionSystem.cs",
                "AutoSkillSystem.cs",
                "PickupSystem.cs",
                "RandomEventSystem.cs",
                "WaveSpawningSystem.cs",
                "PreFightBuffSystem.cs",
                "TowerModifierSystem.cs"
            };
            foreach (string name in systems)
                yield return Path.Combine(RepoRoot, "Systems", name);
        }
    }
}
