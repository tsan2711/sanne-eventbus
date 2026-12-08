using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;

namespace Sanne.EventBus.Generators
{

    internal enum TickSiteKind
    {
        EarlyUpdate = 0,
        FixedUpdate = 1,
        Update      = 2,
        LateUpdate  = 3,
    }

    internal static class SebDescriptors
    {
        private const string Category = "Sanne.EventBus";
        private const string HelpBase = "https://github.com/sanne/eventbus/blob/main/docs/diagnostics.md#";

        public static readonly DiagnosticDescriptor SEB001 = new DiagnosticDescriptor(
            "SEB001",
            "Struct used as an event but missing [Event]",
            "'{0}' uses '{1}' as an event, but that struct has no [Event] — it will NEVER be flushed, " +
            "the listener will never run, and nothing is logged or thrown. Add [Event] to '{1}'.",
            Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb001");

        public static readonly DiagnosticDescriptor SEB008 = new DiagnosticDescriptor(
            "SEB008",
            "Publishing backwards into an earlier phase",
            "'{0}' (phase {1}) has already flushed this frame — publishing it from a listener of '{2}' " +
            "(phase {3}) means it is handled NEXT FRAME. To keep it in the same frame, give '{0}' a phase > {3}. " +
            "(Publishing into the same phase stays in this frame: the cascade loop covers it.)",
            Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb008");

        public static readonly DiagnosticDescriptor SEB012 = new DiagnosticDescriptor(
            "SEB012",
            "Modifier publishes an event",
            "Modifier '{0}' publishes '{1}' inside Modify(). A modifier is a pure transform of the event in " +
            "hand — publishing further events is a listener's job. Move this logic into an IEventListener.",
            Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb012");

        public static readonly DiagnosticDescriptor SEB013 = new DiagnosticDescriptor(
            "SEB013",
            "Listener cannot modify the event",
            "Listeners receive the event as 'in' — read-only. To change '{0}' before other listeners see it, " +
            "use IEventModifier<{0}> with [EventModifier(n)] and register it via Events.{1}.AddModifier.",
            Category, DiagnosticSeverity.Info, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb013");

        public static readonly DiagnosticDescriptor SEB005 = new DiagnosticDescriptor(
            "SEB005",
            "Native event contains a reference-type field",
            "Event '{0}' declares EventStorage.Native but field '{1}' is a reference type ({2}). " +
            "Native means jobs can write it, so the struct must be unmanaged. Drop the reference field, " +
            "or switch back to EventStorage.Managed if you do not publish from jobs.",
            Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb005");

        public static readonly DiagnosticDescriptor SEB010 = new DiagnosticDescriptor(
            "SEB010",
            "[EventPhaseSet] breaks phase-to-tick monotonicity",
            "Enum '{0}': phase '{1}' (= {2}, tick {3}) comes AFTER phase '{4}' (= {5}, tick {6}), " +
            "but its tick runs earlier in the frame. The whole frame is one ordering axis: as the phase " +
            "value rises the tick must not move backwards " +
            "(EarlyUpdate -> FixedUpdate -> Update -> LateUpdate). " +
            "Change the tick of one of the two phases, or change their numeric values.",
            Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb010");

        public static readonly DiagnosticDescriptor SEB010b = new DiagnosticDescriptor(
            "SEB010",
            "Two [EventPhaseSet] enums give one phase value different ticks",
            "Phase {0} is assigned tick {2} by '{1}' but tick {4} by '{3}'. " +
            "A phase value maps to exactly one TickSite across the whole project.",
            Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb010");

        public static readonly DiagnosticDescriptor SEB901 = new DiagnosticDescriptor(
            "SEB901",
            "Native event but the assembly does not reference Unity.Collections",
            "Event '{0}' declares EventStorage.Native, but this assembly does not reference " +
            "Unity.Collections, so AsParallelWriter/ScheduleProducer cannot be generated. Add " +
            "\"Unity.Collections\" to the .asmdef references (until then the event works as Managed).",
            Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb901");

        public static readonly DiagnosticDescriptor SEB015 = new DiagnosticDescriptor(
            "SEB015",
            "Two events compete for one facade name",
            "Event '{0}' gets no facade: the name 'Events.{1}' already belongs to '{2}' in the same " +
            "namespace (a trailing 'Event' is dropped when the facade is named). Left alone, one of the " +
            "two events would have no supported call surface at all. Rename one of the structs, or move " +
            "them into separate namespaces.",
            Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb015");

        public static readonly DiagnosticDescriptor SEB016 = new DiagnosticDescriptor(
            "SEB016",
            "[AutoSubscribe] on a class that is not a listener",
            "'{0}' has [AutoSubscribe] but implements no IEventListener<T>, so there is nothing to " +
            "generate. Add a listener interface, or drop the attribute.",
            Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb016");

        public static readonly DiagnosticDescriptor SEB016b = new DiagnosticDescriptor(
            "SEB016",
            "[AutoSubscribe] requires 'partial'",
            "'{0}' has [AutoSubscribe] but {1} is not declared 'partial', so the generator cannot add " +
            "SubscribeEvents()/UnsubscribeEvents() to it. Add the 'partial' keyword " +
            "(for a nested type, every enclosing class needs it too).",
            Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb016");

        public static readonly DiagnosticDescriptor SEB017 = new DiagnosticDescriptor(
            "SEB017",
            "SubscribeEvents() is never called",
            "'{0}' has [AutoSubscribe], but nothing in the class ever calls SubscribeEvents() — the " +
            "listener will NEVER receive an event, and nothing is logged or thrown. Call it wherever the " +
            "object starts living: OnEnable() for a MonoBehaviour, Start() for an IStartable, a " +
            "constructor or Initialize() for a plain service.",
            Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb017");

        public static readonly DiagnosticDescriptor SEB018 = new DiagnosticDescriptor(
            "SEB018",
            "SubscribeEvents() without a matching UnsubscribeEvents()",
            "'{0}' calls SubscribeEvents() but nothing ever calls UnsubscribeEvents(). The bus holds a " +
            "strong reference to every listener: the object will live forever and keep receiving events " +
            "long after you consider it dead. Call UnsubscribeEvents() at the opposite end of the " +
            "lifecycle: OnDisable(), Dispose(), or Deinitialize().",
            Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb018");

        public static readonly DiagnosticDescriptor SEB019 = new DiagnosticDescriptor(
            "SEB019",
            "Publishing after the event's flush point in the frame",
            "'{0}' is published from {1}, but its phase ({2}) flushes at {3}, which has already run by " +
            "that point in the frame — listeners will not see this event until the NEXT FRAME. " +
            "Two ways to fix it: move the phase later by putting [Tick(TickSite.{4})] on the " +
            "[EventPhaseSet] member for phase {2}, or publish from a method that runs before the {3} " +
            "flush ({5}). If the one-frame delay is intentional, suppress SEB019 here.",
            Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb019");

        public static readonly DiagnosticDescriptor SEB020 = new DiagnosticDescriptor(
            "SEB020",
            "[ListenerOrder] on a class that is not a listener",
            "'{0}' has [ListenerOrder] but implements no IEventListener<T>, so the attribute does " +
            "nothing. Add a listener interface, or drop the attribute. To order a modifier instead, " +
            "use [EventModifier(n)].",
            Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb020");

        public static readonly DiagnosticDescriptor SEB021 = new DiagnosticDescriptor(
            "SEB021",
            "MonoBehaviour listener subscribes but never unsubscribes",
            "'{0}' is a MonoBehaviour that subscribes to the bus but never unsubscribes. Destroying the " +
            "GameObject does not detach it — the bus keeps a strong reference and keeps calling OnEvent " +
            "on a destroyed object, which throws MissingReferenceException on every event from then on. " +
            "In the editor the bus notices and detaches it for you, but that safety net is stripped from " +
            "release builds, so this only breaks once you ship. Fix it by adding [AutoSubscribe] (the " +
            "generator writes OnEnable/OnDisable for you) or by unsubscribing in OnDisable().",
            Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb021");

        public static readonly DiagnosticDescriptor SEB011 = new DiagnosticDescriptor(
            "SEB011",
            "Large event struct",
            "Event '{0}' is roughly {1} bytes (> 64). Every event is copied twice (enqueue + dequeue) — " +
            "consider carrying an ID and looking the data up instead of embedding it.",
            Category, DiagnosticSeverity.Info, isEnabledByDefault: true,
            helpLinkUri: HelpBase + "seb011");
    }

    internal readonly struct EventModel
    {
        public const int DefaultPhase = 500;

        public readonly INamedTypeSymbol Symbol;
        public readonly int              Phase;
        public readonly TickSiteKind     Tick;
        public readonly bool             Native;
        public readonly string           FullName;
        public readonly string           FacadeName;
        public readonly string           Namespace;
        public readonly string           SourceFile;
        public readonly int              SourceLine;

        private EventModel(INamedTypeSymbol symbol, int phase, TickSiteKind tick, bool native,
                           string fullName, string facadeName, string ns, string file, int line)
        {
            Symbol = symbol; Phase = phase; Tick = tick; Native = native;
            FullName = fullName; FacadeName = facadeName; Namespace = ns;
            SourceFile = file; SourceLine = line;
        }

        public static bool TryParse(INamedTypeSymbol symbol, PhaseMap map,
                                    List<Diagnostic> diagnostics, out EventModel model)
        {
            model = default;
            if (symbol == null) return false;

            AttributeData attr = null;
            foreach (var ad in symbol.GetAttributes())
            {
                if (ad.AttributeClass?.ToDisplayString() == "Sanne.EventBus.EventAttribute")
                {
                    attr = ad;
                    break;
                }
            }
            if (attr == null) return false;

            int phase = DefaultPhase;
            bool native = false;
            var args = attr.ConstructorArguments;
            if (args.Length >= 1 && args[0].Value != null)
                phase = Convert.ToInt32(args[0].Value);
            if (args.Length >= 2 && args[1].Value != null)
                native = Convert.ToInt32(args[1].Value) == 1;

            if (native)
            {
                foreach (var member in symbol.GetMembers())
                {
                    if (member is IFieldSymbol f && !f.IsStatic && f.Type.IsReferenceType)
                    {
                        diagnostics.Add(Diagnostic.Create(SebDescriptors.SEB005,
                            f.Locations.Length > 0 ? f.Locations[0] : symbol.Locations[0],
                            symbol.Name, f.Name, f.Type.ToDisplayString()));
                        return false;
                    }
                }
            }

            int size = EstimateSize(symbol, depth: 0);
            if (size > 64)
            {
                diagnostics.Add(Diagnostic.Create(SebDescriptors.SEB011,
                    symbol.Locations.Length > 0 ? symbol.Locations[0] : Location.None,
                    symbol.Name, size));
            }

            string fullName = symbol.ToDisplayString();
            string ns = symbol.ContainingNamespace != null && !symbol.ContainingNamespace.IsGlobalNamespace
                ? symbol.ContainingNamespace.ToDisplayString()
                : string.Empty;

            string file = string.Empty;
            int line = 0;
            if (symbol.Locations.Length > 0 && symbol.Locations[0].SourceTree != null)
            {
                var span = symbol.Locations[0].GetLineSpan();
                file = span.Path ?? string.Empty;
                line = span.StartLinePosition.Line + 1;
            }

            model = new EventModel(symbol, phase, map.TickOf(phase), native,
                                   fullName, StripEventSuffix(symbol.Name), ns, file, line);
            return true;
        }

        public EventModel AsManaged()
            => new EventModel(Symbol, Phase, Tick, native: false,
                              FullName, FacadeName, Namespace, SourceFile, SourceLine);

        public static bool TryGetDeclaredPhase(INamedTypeSymbol symbol, out int phase)
        {
            phase = DefaultPhase;
            if (symbol == null) return false;
            foreach (var ad in symbol.GetAttributes())
            {
                if (ad.AttributeClass?.ToDisplayString() != "Sanne.EventBus.EventAttribute") continue;
                var args = ad.ConstructorArguments;
                if (args.Length >= 1 && args[0].Value != null)
                    phase = Convert.ToInt32(args[0].Value);
                return true;
            }
            return false;
        }

        public static string StripEventSuffix(string name)
        {
            if (name.Length > "Event".Length && name.EndsWith("Event", StringComparison.Ordinal))
                return name.Substring(0, name.Length - "Event".Length);
            return name;
        }

        private static int EstimateSize(ITypeSymbol type, int depth)
        {
            if (depth > 4) return 8;

            switch (type.SpecialType)
            {
                case SpecialType.System_Boolean:
                case SpecialType.System_Byte:
                case SpecialType.System_SByte:  return 1;
                case SpecialType.System_Char:
                case SpecialType.System_Int16:
                case SpecialType.System_UInt16: return 2;
                case SpecialType.System_Int32:
                case SpecialType.System_UInt32:
                case SpecialType.System_Single: return 4;
                case SpecialType.System_Int64:
                case SpecialType.System_UInt64:
                case SpecialType.System_Double: return 8;
                case SpecialType.System_Decimal: return 16;
            }

            if (type.TypeKind == TypeKind.Enum)
                return type is INamedTypeSymbol en && en.EnumUnderlyingType != null
                    ? EstimateSize(en.EnumUnderlyingType, depth + 1) : 4;

            if (type.IsReferenceType || type.TypeKind == TypeKind.Pointer) return 8;

            if (type.TypeKind == TypeKind.Struct)
            {
                int total = 0;
                foreach (var m in type.GetMembers())
                    if (m is IFieldSymbol f && !f.IsStatic)
                        total += EstimateSize(f.Type, depth + 1);
                return Math.Max(total, 1);
            }

            return 8;
        }
    }
}
