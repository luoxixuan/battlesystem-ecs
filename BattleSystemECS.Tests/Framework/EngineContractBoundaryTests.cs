using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using BattleSystemECS.Core;
using BattleSystemECS.Systems;
using BattleSystemECS.Tests.Infrastructure;
using Xunit;

namespace BattleSystemECS.Tests.Framework
{
    public sealed class EngineContractBoundaryTests
    {
        private static Assembly LoadEngineAssembly()
        {
            var reference = Assert.Single(typeof(FrameScheduler).Assembly.GetReferencedAssemblies(),
                candidate => string.Equals(candidate.Name, "BattleSystemECS.Engine", StringComparison.Ordinal));
            return Assembly.Load(reference);
        }

        private static void VisitPublicSurface(Type type, string source, ISet<Type> visited,
            ISet<string> offenders)
        {
            type = Unwrap(type);
            AddConcreteSystemType(type, source, offenders);
            if (type.Assembly != typeof(FrameScheduler).Assembly || !IsOrchestrationType(type) || !visited.Add(type)) return;

            const BindingFlags declared = BindingFlags.DeclaredOnly | BindingFlags.Instance |
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (FieldInfo field in type.GetFields(declared).Where(IsPublicOrProtected))
                VisitPublicSurface(field.FieldType, source + "." + field.Name, visited, offenders);
            foreach (PropertyInfo property in type.GetProperties(declared).Where(property =>
                property.GetAccessors(true).Any(IsPublicOrProtected)))
                VisitPublicSurface(property.PropertyType, source + "." + property.Name, visited, offenders);
            foreach (MethodInfo method in type.GetMethods(declared).Where(IsPublicOrProtected))
            {
                VisitPublicSurface(method.ReturnType, source + "." + method.Name + ":return", visited, offenders);
                foreach (ParameterInfo parameter in method.GetParameters())
                    VisitPublicSurface(parameter.ParameterType, source + "." + method.Name + ":" + parameter.Name, visited, offenders);
            }
            foreach (ConstructorInfo constructor in type.GetConstructors(declared).Where(IsPublicOrProtected))
                foreach (ParameterInfo parameter in constructor.GetParameters())
                    VisitPublicSurface(parameter.ParameterType, source + ".ctor:" + parameter.Name, visited, offenders);
        }

        private static bool IsSystemGroupType(Type type) =>
            type.Namespace == typeof(FrameScheduler).Namespace && type.IsClass &&
            type.Name.EndsWith("Group", StringComparison.Ordinal) && !type.IsNested;

        private static bool IsOrchestrationType(Type type) =>
            type == typeof(FrameScheduler) ||
            IsSystemGroupType(type) ||
            type.Name.IndexOf("FrameGraph", StringComparison.Ordinal) >= 0 ||
            type.Name.IndexOf("FrameExecution", StringComparison.Ordinal) >= 0;

        private static void AddConcreteContentEdge(Type owner, Type candidate, ISet<Type> ownerTypes, string source,
            ISet<string> offenders)
        {
            if (candidate.IsByRef || candidate.IsArray || candidate.IsPointer)
            {
                AddConcreteContentEdge(owner, candidate.GetElementType()!, ownerTypes, source, offenders);
                return;
            }
            if (candidate.IsGenericType)
                foreach (Type argument in candidate.GetGenericArguments())
                    AddConcreteContentEdge(owner, argument, ownerTypes, source, offenders);
            Type? concrete = candidate;
            while (concrete != null && !ownerTypes.Contains(concrete)) concrete = concrete.DeclaringType;
            if (concrete != null && concrete != owner)
                offenders.Add(source + " -> " + concrete.FullName);
        }

        private static Type Unwrap(Type type)
        {
            while (type.IsByRef || type.IsArray || type.IsPointer) type = type.GetElementType()!;
            return type;
        }

        private static void AddConcreteReference(MemberInfo reference, ISet<string> offenders)
        {
            Type? type = reference as Type ?? reference.DeclaringType;
            if (type != null) AddConcreteType(type, reference.ToString() ?? reference.Name, offenders);
        }

        private static void AddConcreteType(Type type, string source, ISet<string> offenders)
        {
            if (type.IsByRef || type.IsArray || type.IsPointer) AddConcreteType(type.GetElementType()!, source, offenders);
            if (type.IsGenericType)
                foreach (Type argument in type.GetGenericArguments()) AddConcreteType(argument, source, offenders);
            string ns = type.Namespace ?? string.Empty;
            if (ns.StartsWith("BattleSystemECS.Systems", StringComparison.Ordinal) || ns.StartsWith("BattleSystemECS.Core.GAS", StringComparison.Ordinal))
                offenders.Add(source + " -> " + type.FullName);
        }

        private static bool IsPublicOrProtected(FieldInfo field) =>
            field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly;

        private static bool IsPublicOrProtected(MethodBase method) =>
            method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

        private static void AddConcreteSystemType(Type type, string source, ISet<string> offenders)
        {
            if (type.IsByRef || type.IsArray || type.IsPointer)
            {
                AddConcreteSystemType(type.GetElementType()!, source, offenders);
                return;
            }
            if (type.IsGenericType)
                foreach (Type argument in type.GetGenericArguments())
                    AddConcreteSystemType(argument, source, offenders);
            string ns = type.Namespace ?? string.Empty;
            if (ns.StartsWith("BattleSystemECS.Systems", StringComparison.Ordinal))
                offenders.Add(source + " -> " + type.FullName);
        }
    }
}
