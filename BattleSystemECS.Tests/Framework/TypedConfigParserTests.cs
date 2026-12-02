using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Reflection;
using System.Reflection.Emit;
using BattleSystemECS.Config;
using BattleSystemECS.Core.GAS;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class TypedConfigParserTests
    {
        [Fact]
        public void ProductionParserPreservesLegacyMainConfigurationGolden()
        {
            string json = File.ReadAllText("game_config.json");
            var typed = TypedGameConfigParser.ParseProduction(json, "game_config.json");
            var legacy = GameConfigLoader.LoadConfig(new MockRenderer());

            Assert.Equal(legacy.MonsterTypes.Count, typed.MonsterTypes.Count);
            Assert.Equal(legacy.TowerTypes.Count, typed.TowerTypes.Count);
            Assert.Equal(legacy.Skills.Count, typed.Skills.Count);
            Assert.Equal(legacy.Levels.Count, typed.Levels.Count);
            Assert.Equal(legacy.Combo.TriggerThreshold, typed.Combo.TriggerThreshold);
            Assert.Equal(legacy.PositionalDamage.Enabled, typed.PositionalDamage.Enabled);
            Assert.Equal(legacy.Skills[0].HealPercent, typed.Skills[0].HealPercent);
            for (int i = 0; i < legacy.Skills.Count; i++)
                Assert.Equal(JsonSerializer.Serialize(legacy.Skills[i]), JsonSerializer.Serialize(typed.Skills[i]));
        }

        [Fact]
        public void ProductionParserRejectsUnknownMainConfigurationField()
        {
            string json = MinimalJson("\"AreaShape\":\"single\"", "", "\"triggerThreshold\":1");
            json = json.Substring(0, json.Length - 1) + ",\"UnexpectedRoot\":true}";

            var error = Assert.Throws<CatalogValidationException>(() =>
                TypedGameConfigParser.ParseProduction(json, "main-unknown.json"));

            Assert.Contains("main-unknown.json", error.Message, StringComparison.Ordinal);
            Assert.Contains("$.UnexpectedRoot", error.Message, StringComparison.Ordinal);
        }

        private static string MinimalJson(string skillFields, string towerFields, string comboFields)
        {
            return "{" +
                "\"Player\":{\"Name\":\"Player\",\"AttackDamage\":1,\"MaxHealth\":10}," +
                "\"MonsterTypes\":[{\"Name\":\"Enemy\",\"Type\":\"Normal\",\"Health\":10}]," +
                "\"Towers\":[{\"Name\":\"Tower\",\"Type\":\"Basic\",\"Damage\":1,\"AttackSpeed\":1" + Comma(towerFields) + "}]," +
                "\"Skills\":[{\"Name\":\"Skill\"" + Comma(skillFields) + "}]," +
                "\"Levels\":[{\"LevelNumber\":1,\"WaveCount\":1,\"Waves\":[]}]," +
                "\"Combo\":{" + comboFields + "}}";
        }

        private static string Comma(string value) => string.IsNullOrEmpty(value) ? "" : "," + value;

        private static SkillConfig ParsePlayerAlias(string name, string fields)
        {
            string json = MinimalJson(fields, "", "\"triggerThreshold\":1");
            json = json.Replace("\"Skills\":[{\"Name\":\"Skill\"",
                "\"Skills\":[{\"Name\":" + JsonSerializer.Serialize(name), StringComparison.Ordinal);
            return Assert.Single(TypedGameConfigParser.ParseProduction(json, "player.json").Skills);
        }

        private static void AssertAliasConflict(GameplayCatalog catalog, SkillConfig source, string field)
        {
            var error = Assert.Throws<CatalogValidationException>(() =>
                CatalogCompiler.ValidatePlayerSkillAliases(catalog, new[] { source }, "player.json"));
            Assert.Contains(field, error.Message, StringComparison.Ordinal);
        }

        private static SkillConfig CloneSkill(SkillConfig source) =>
            JsonSerializer.Deserialize<SkillConfig>(JsonSerializer.Serialize(source))!;

        private static GameplayCatalog BuildCatalogWithAbility(GameplayCatalog source, AbilityDefinition replacement)
        {
            var abilities = source.AbilityDefinitions.ToArray();
            abilities[replacement.Id.Value] = replacement;
            return new GameplayCatalog(abilities, source.Targetings, source.Effects, source.Executions,
                source.Triggers, source.Modifiers, source.Aliases);
        }

        private static string WriteTemporaryJson(string json)
        {
            string path = Path.Combine(Path.GetTempPath(), "typed_catalog_" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, json);
            return path;
        }

        private static bool ReferencesMetadataToken(System.Reflection.MethodInfo method, int metadataToken)
        {
            byte[] body = method.GetMethodBody()!.GetILAsByteArray()!;
            byte[] token = BitConverter.GetBytes(metadataToken);
            for (int i = 0; i <= body.Length - token.Length; i++)
            {
                int offset = 0;
                while (offset < token.Length && body[i + offset] == token[offset]) offset++;
                if (offset == token.Length) return true;
            }
            return false;
        }

        private static HashSet<MethodBase> CollectTransitiveProjectCalls(IEnumerable<MethodInfo> roots,
            params System.Reflection.Assembly[] projectAssemblies)
        {
            var result = new HashSet<MethodBase>();
            var visited = new HashSet<MethodBase>();
            var queue = new Queue<MethodBase>(roots);
            while (queue.Count > 0)
            {
                var method = queue.Dequeue();
                if (!visited.Add(method)) continue;
                foreach (var called in GetCalledMethods(method))
                {
                    result.Add(called);
                    if (called.DeclaringType != null && projectAssemblies.Contains(called.DeclaringType.Assembly))
                        queue.Enqueue(called);
                }
            }
            return result;
        }

        private static IEnumerable<MethodBase> GetCalledMethods(MethodBase method)
        {
            byte[] body = method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
            var oneByte = new Dictionary<byte, OpCode>();
            var twoByte = new Dictionary<byte, OpCode>();
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.GetValue(null) is not OpCode code) continue;
                ushort value = unchecked((ushort)code.Value);
                if (value < 0x100) oneByte[(byte)value] = code;
                else if ((value & 0xff00) == 0xfe00) twoByte[(byte)(value & 0xff)] = code;
            }
            int offset = 0;
            while (offset < body.Length)
            {
                byte first = body[offset++];
                OpCode code;
                if (first == 0xfe)
                {
                    if (offset >= body.Length || !twoByte.TryGetValue(body[offset++], out code))
                        throw new InvalidOperationException("unresolved two-byte opcode in " + method);
                }
                else if (!oneByte.TryGetValue(first, out code))
                    throw new InvalidOperationException("unresolved opcode in " + method);

                int operandSize = OperandSize(code.OperandType, body, offset);
                if (offset + operandSize > body.Length)
                    throw new InvalidOperationException("truncated IL operand in " + method);
                if (code.OperandType == OperandType.InlineMethod || code.OperandType == OperandType.InlineTok)
                {
                    int token = BitConverter.ToInt32(body, offset);
                    Type[]? typeContext = method.DeclaringType != null && method.DeclaringType.IsGenericType
                        ? method.DeclaringType.GetGenericArguments() : null;
                    Type[]? methodContext = method.IsGenericMethod ? method.GetGenericArguments() : null;
                    MemberInfo? resolved;
                    try
                    {
                        resolved = code.OperandType == OperandType.InlineMethod
                            ? method.Module.ResolveMethod(token, typeContext, methodContext)
                            : method.Module.ResolveMember(token, typeContext, methodContext);
                    }
                    catch (Exception error) when (error is ArgumentException || error is BadImageFormatException ||
                                                  error is InvalidOperationException)
                    {
                        throw new InvalidOperationException("unresolved method token 0x" + token.ToString("X8") +
                            " in project method " + method, error);
                    }
                    if (resolved == null)
                        throw new InvalidOperationException("null method token resolution in " + method);
                    if (resolved is MethodBase called) yield return called;
                }
                offset += operandSize;
            }
        }

        private static int OperandSize(OperandType type, byte[] body, int offset)
        {
            switch (type)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    int count = BitConverter.ToInt32(body, offset);
                    return 4 + count * 4;
                default: return 4;
            }
        }

        private static bool IsForbiddenParserMethod(MethodBase method) =>
            method.Name == "ParseLegacyGameConfig" || method.Name.StartsWith("Extract", StringComparison.Ordinal) ||
            method.Name.StartsWith("DefGet", StringComparison.Ordinal);

        private static bool IsReflectionDispatchMethod(MethodBase method)
        {
            Type? type = method.DeclaringType;
            return type != null &&
                (typeof(MethodBase).IsAssignableFrom(type) && method.Name == "Invoke" ||
                 type == typeof(Type) && (method.Name == "GetMethod" || method.Name == "GetMethods" ||
                                          method.Name == "GetMember" || method.Name == "InvokeMember") ||
                 type == typeof(Delegate) && method.Name == "CreateDelegate");
        }

        private static void ArchitectureProbeRoot() => ArchitectureProbeIntermediate();
        private static void ArchitectureProbeIntermediate() => ExtractArchitectureProbe();
        private static void ExtractArchitectureProbe() { }
        private static void GenericArchitectureProbeRoot() => GenericArchitectureProbeIntermediate(1);
        private static void GenericArchitectureProbeIntermediate<T>(T value) => ExtractGenericArchitectureProbe(value);
        private static void ExtractGenericArchitectureProbe<T>(T value) { }

        private static AbilityDefinition FindAbilityWithExecution(GameplayCatalog catalog,
            ExecutionOperation operation, out ExecutionDefinition execution)
        {
            foreach (var ability in catalog.AbilityDefinitions)
            {
                foreach (var executionId in ability.Executions)
                {
                    if (!catalog.TryGetExecution(executionId, out var candidate) || candidate.Operation != operation) continue;
                    execution = candidate;
                    return ability;
                }
            }
            throw new InvalidOperationException("required Catalog execution was not found: " + operation);
        }

        private static string RepositoryRoot()
        {
            string directory = Directory.GetCurrentDirectory();
            while (!File.Exists(Path.Combine(directory, "BattleSystemECS.csproj")))
                directory = Directory.GetParent(directory)?.FullName ?? throw new DirectoryNotFoundException("repository root not found");
            return directory;
        }
    }
}
