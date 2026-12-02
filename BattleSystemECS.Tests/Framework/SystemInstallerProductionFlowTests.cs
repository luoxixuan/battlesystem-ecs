using System;
using BattleSystemECS.Components;
using BattleSystemECS.Core;
using BattleSystemECS.Config;
using Xunit;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using BattleSystemECS.Tests.Infrastructure;
using System.Collections.Generic;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class SystemInstallerProductionFlowTests
    {
        [Fact]
        public void ProductionInstallerBuildsAndSealsTheRealRegistryComposition()
        {
            var store = new ComponentStore();
            var config = GameConfigLoader.LoadConfigStrict(new NullLogger());
            var logger = new NullLogger();
            var stateMachine = new StateMachine();
            var scheduler = new FrameScheduler(store, config);
            var registry = new SystemRegistry();

            var installer = new ProductionSystemInstaller();
            installer.Install(registry, store, config, logger, 0,
                stateMachine, scheduler);

            Assert.True(scheduler.IsCompositionSealed);
            Assert.Equal(FrameGraphCompositionKind.ProductionRegistry, scheduler.CompositionKind);
            Assert.All(scheduler.FrameGraphPlan, node =>
                Assert.True(node.Metadata.AccessProfile.RequiresSystemBinding,
                    "Production node bypassed registration contract: " + node.Metadata.Id.Value));
            Assert.NotNull(registry.Skill);
            Assert.NotNull(registry.EnemyAI);
            Assert.Contains(installer.LastDescriptors, d => d.Id.IndexOf("Skill", StringComparison.Ordinal) >= 0 && d.State == SystemRegistrationState.Registered);
            Assert.Equal(installer.LastDescriptors.Count, System.Linq.Enumerable.Select(installer.LastDescriptors, d => d.Id).Distinct(StringComparer.Ordinal).Count());
        }

        private static Delegate CreateClosureProbe(SystemRegistry registry) => () => _ = registry.Skill;

        [Fact]
        public void LedgerGeneratorIsDeterministicAndGeneratedArtifactsAreCurrent()
        {
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            string script = Path.Combine(root, "tools", "generate-system-registry-ledger.ps1");
            string temp = Path.Combine(Path.GetTempPath(), "m7-ledger-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string ledger1 = Path.Combine(temp, "ledger-1.md");
                string manifest1 = Path.Combine(temp, "manifest-1.cs");
                string ledger2 = Path.Combine(temp, "ledger-2.md");
                string manifest2 = Path.Combine(temp, "manifest-2.cs");
                RunGenerator(script, ledger1, manifest1);
                RunGenerator(script, ledger2, manifest2);

                Assert.Equal(File.ReadAllText(ledger1), File.ReadAllText(ledger2));
                Assert.Equal(File.ReadAllText(manifest1), File.ReadAllText(manifest2));
                Assert.Equal(NormalizeNewlines(File.ReadAllText(Path.Combine(root, "docs", "ecs-gas-m7-nullable-ledger.md"))),
                    NormalizeNewlines(File.ReadAllText(ledger1)));
                Assert.Equal(NormalizeNewlines(File.ReadAllText(Path.Combine(root, "Core", "SystemRegistrationManifest.generated.cs"))),
                    NormalizeNewlines(File.ReadAllText(manifest1)));

                string rootA = Path.Combine(temp, "absolute-root-a");
                string rootB = Path.Combine(temp, "different-absolute-root-b");
                foreach (string copyRoot in new[] { rootA, rootB })
                {
                    Directory.CreateDirectory(Path.Combine(copyRoot, "Core"));
                    Directory.CreateDirectory(Path.Combine(copyRoot, "tools"));
                    File.Copy(Path.Combine(root, "Core", "SystemRegistry.cs"), Path.Combine(copyRoot, "Core", "SystemRegistry.cs"));
                    File.Copy(Path.Combine(root, "tools", "system-registration-spec.json"), Path.Combine(copyRoot, "tools", "system-registration-spec.json"));
                }
                string crossLedgerA = Path.Combine(rootA, "ledger.md");
                string crossManifestA = Path.Combine(rootA, "manifest.cs");
                string crossLedgerB = Path.Combine(rootB, "ledger.md");
                string crossManifestB = Path.Combine(rootB, "manifest.cs");
                RunGenerator(script, crossLedgerA, crossManifestA,
                    Path.Combine(rootA, "Core", "SystemRegistry.cs"), Path.Combine(rootA, "tools", "system-registration-spec.json"));
                RunGenerator(script, crossLedgerB, crossManifestB,
                    Path.Combine(rootB, "Core", "SystemRegistry.cs"), Path.Combine(rootB, "tools", "system-registration-spec.json"));
                string crossLedger = File.ReadAllText(crossLedgerA);
                string crossManifest = File.ReadAllText(crossManifestA);
                Assert.Equal(crossLedger, File.ReadAllText(crossLedgerB));
                Assert.Equal(crossManifest, File.ReadAllText(crossManifestB));
                Assert.DoesNotMatch(@"[A-Za-z]:\\", crossLedger + crossManifest);
                Assert.DoesNotContain(root, crossLedger + crossManifest, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(temp, crossLedger + crossManifest, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                Directory.Delete(temp, recursive: true);
            }
        }

        private static string NormalizeNewlines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

        private static void RunGenerator(string script, string ledger, string manifest,
            string? source = null, string? spec = null)
        {
            var start = new ProcessStartInfo("pwsh")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-File");
            start.ArgumentList.Add(script);
            start.ArgumentList.Add("-Output");
            start.ArgumentList.Add(ledger);
            start.ArgumentList.Add("-ManifestOutput");
            start.ArgumentList.Add(manifest);
            if (source != null)
            {
                start.ArgumentList.Add("-Source");
                start.ArgumentList.Add(source);
            }
            if (spec != null)
            {
                start.ArgumentList.Add("-Spec");
                start.ArgumentList.Add(spec);
            }
            using Process process = Process.Start(start)!;
            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0,
                $"Ledger generator failed with exit {process.ExitCode}.\nstdout:\n{stdout}\nstderr:\n{stderr}");
        }

        private static string RunGeneratorExpectFailure(string script, string ledger, string manifest,
            string source, string spec)
        {
            var start = new ProcessStartInfo("pwsh")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false
            };
            foreach (string argument in new[]
            {
                "-NoProfile", "-File", script, "-Output", ledger, "-ManifestOutput", manifest,
                "-Source", source, "-Spec", spec
            }) start.ArgumentList.Add(argument);
            using Process process = Process.Start(start)!;
            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.NotEqual(0, process.ExitCode);
            return stdout + stderr;
        }

        private static FrameGraphValidationException ContractMismatch(FrameNodeAdapter node)
        {
            var binding = Binding("node.contract", "OwnerA");
            return Assert.Throws<FrameGraphValidationException>(() =>
                FrameRegistrationContractCatalog.ValidateContractSet(
                    new[] { Entry("OwnerA", binding) }, new[] { node },
                    new[] { "ComponentStore", "registration.OwnerA" }, _ => true));
        }

        private static FrameBindingRegistration Binding(string nodeId, string owner,
            FramePhaseMask phase = FramePhaseMask.Build,
            FrameExecutionSemantics executionPolicy = FrameExecutionSemantics.SerialUpdate)
            => new FrameBindingRegistration(nodeId, owner, phase, executionPolicy,
                new[] { "ComponentStore", "registration." + owner }, Array.Empty<string>());

        private static SystemRegistrationEntry Entry(string id,
            FrameBindingRegistration? binding = null, bool enabled = true)
        {
            SystemFactory? factory = enabled ? (_, _, _, _, _, _, _) => { } : null;
            SystemWire? wire = enabled ? (_, _, _) => { } : null;
            SystemBind? bind = enabled ? (_, _) => { } : null;
            return new SystemRegistrationEntry(id, id, enabled ? "ProbeSystem" : "disabled",
                Array.Empty<string>(), enabled ? "production-probe" : "feature-disabled", "test",
                enabled ? "registration." + id : "registration." + id,
                enabled ? new[] { "registration." + id } : Array.Empty<string>(),
                binding.HasValue ? new[] { binding.Value } : Array.Empty<FrameBindingRegistration>(),
                enabled, true, RegistrationStage.Construction, RegistrationStage.Wiring,
                RegistrationStage.Binding, factory, wire, bind);
        }

        private static FrameNodeAdapter Node(string nodeId, string owner,
            FramePhaseMask phase = FramePhaseMask.Build,
            FrameExecutionSemantics executionPolicy = FrameExecutionSemantics.SerialUpdate)
        {
            var metadata = new FrameNodeMetadata(nodeId, phase, FrameTimeDomain.Build,
                executionPolicy, requiredDependencies: new[] { "ComponentStore", "registration.OwnerA" },
                bindingId: new FrameBindingId("test." + nodeId), owner: new FrameAccessOwner(owner),
                requiresSystemBinding: true);
            return new FrameNodeAdapter(metadata, new DelegateSystem(_ => { }));
        }

        private static int SubscriptionCount(object owner, string eventField)
        {
            if (owner is ComponentStore store)
            {
                if (eventField == "OnEnemyKilled") return store.EnemyKilledSubscriberCount;
                if (eventField == "OnTowerKill") return store.TowerKillSubscriberCount;
            }
            var field = owner.GetType().GetField(eventField,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            return (field!.GetValue(owner) as Delegate)?.GetInvocationList().Length ?? 0;
        }

        private sealed class NullLogger : IRenderer
        {
            public void Log(string message) { }
            public void LogBattle(string message) { }
            public void LogDamage(string attacker, string defender, float damage, bool isCritical) { }
            public void LogDeath(string entity) { }
            public void LogWin(string winner) { }
            public void LogBattleStart(string battleName) { }
            public void LogTurn(int turn) { }
        }

        private sealed class CapturingLogger : IRenderer
        {
            public System.Collections.Generic.List<string> Messages { get; } = new System.Collections.Generic.List<string>();
            public void Log(string message) => Messages.Add(message);
            public void LogBattle(string message) { }
            public void LogDamage(string attacker, string defender, float damage, bool isCritical) { }
            public void LogDeath(string entity) { }
            public void LogWin(string winner) { }
            public void LogBattleStart(string battleName) { }
            public void LogTurn(int turn) { }
        }
    }
}
