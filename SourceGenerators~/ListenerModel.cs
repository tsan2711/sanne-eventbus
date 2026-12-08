using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Generic;

namespace Sanne.EventBus.Generators
{

    internal sealed class ListenerModel
    {
        public const string SubscribeMethod   = "SubscribeEvents";
        public const string UnsubscribeMethod = "UnsubscribeEvents";

        public INamedTypeSymbol Symbol;
        public List<INamedTypeSymbol> EventTypes;
        public bool GeneratesLifecycle;
        public bool IsPartial;
        public INamedTypeSymbol NonPartialType;

        public static bool HasAutoSubscribe(INamedTypeSymbol type)
        {
            if (type == null) return false;
            foreach (var ad in type.GetAttributes())
                if (ad.AttributeClass?.ToDisplayString() == "Sanne.EventBus.AutoSubscribeAttribute")
                    return true;
            return false;
        }

        public static ListenerModel Build(INamedTypeSymbol type)
        {
            var events = new List<INamedTypeSymbol>();
            var seen   = new HashSet<string>();

            foreach (var iface in type.AllInterfaces)
            {
                var def = iface.OriginalDefinition;
                if (def.MetadataName != "IEventListener`1") continue;
                if (def.ContainingNamespace?.ToDisplayString() != "Sanne.EventBus") continue;
                if (!(iface.TypeArguments[0] is INamedTypeSymbol arg)) continue;
                if (arg.TypeKind != TypeKind.Struct) continue;

                string key = arg.ToDisplayString();
                if (seen.Add(key)) events.Add(arg);
            }

            events.Sort((a, b) => string.CompareOrdinal(a.ToDisplayString(), b.ToDisplayString()));

            INamedTypeSymbol nonPartial = null;
            bool partial = IsDeclaredPartial(type);
            if (!partial) nonPartial = type;

            for (var outer = type.ContainingType; outer != null && nonPartial == null; outer = outer.ContainingType)
            {
                if (!IsDeclaredPartial(outer)) nonPartial = outer;
            }

            return new ListenerModel
            {
                Symbol             = type,
                EventTypes         = events,
                IsPartial          = nonPartial == null,
                NonPartialType     = nonPartial,
                GeneratesLifecycle = IsMonoBehaviour(type) && !DeclaresLifecycleInUserSource(type),
            };
        }

        public static bool IsMonoBehaviour(INamedTypeSymbol type)
        {
            for (var t = type; t != null; t = t.BaseType)
                if (t.ToDisplayString() == "UnityEngine.MonoBehaviour") return true;
            return false;
        }

        public static bool DeclaresLifecycleInUserSource(INamedTypeSymbol type)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                if (t.SpecialType == SpecialType.System_Object) break;
                if (t.ToDisplayString() == "UnityEngine.MonoBehaviour") break;

                if (DeclaresMethod(t, "OnEnable") || DeclaresMethod(t, "OnDisable")) return true;
            }
            return false;
        }

        private static bool DeclaresMethod(INamedTypeSymbol type, string name)
        {
            foreach (var member in type.GetMembers(name))
            {
                if (!(member is IMethodSymbol m) || m.Parameters.Length != 0) continue;
                if (IsFullyGenerated(m)) continue;
                return true;
            }
            return false;
        }

        private static bool IsFullyGenerated(ISymbol symbol)
        {
            if (symbol.Locations.Length == 0) return false;
            foreach (var loc in symbol.Locations)
                if (!IsGeneratedPath(loc.SourceTree?.FilePath)) return false;
            return true;
        }

        public static bool IsGeneratedPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return path.EndsWith(".g.cs", System.StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".generated.cs", System.StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDeclaredPartial(INamedTypeSymbol type)
        {
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                if (IsGeneratedPath(reference.SyntaxTree?.FilePath)) continue;
                if (reference.GetSyntax() is TypeDeclarationSyntax decl &&
                    decl.Modifiers.IndexOf(SyntaxKind.PartialKeyword) >= 0)
                    return true;
            }
            return false;
        }
    }
}
