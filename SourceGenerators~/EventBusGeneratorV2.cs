using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Sanne.EventBus.Generators
{
    [Generator]
    public class EventBusGeneratorV2 : IIncrementalGenerator
    {

        private const int MaxRounds = 8;

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {

            var candidates = context.SyntaxProvider
                .CreateSyntaxProvider(
                    predicate:  (node, _) => node is StructDeclarationSyntax sds && sds.AttributeLists.Count > 0,
                    transform:  (ctx, _)  => GetMetadataName(ctx))
                .Where(x => x != null);

            var compilationAndStructs = context.CompilationProvider.Combine(candidates.Collect());

            context.RegisterSourceOutput(compilationAndStructs, (spc, pair) =>
            {
                var compilation   = pair.Left;
                var metadataNames = pair.Right;
                if (metadataNames.IsDefaultOrEmpty) return;

                var diagnostics = new List<Diagnostic>();
                var phaseMap    = PhaseMap.Build(compilation, diagnostics);

                var events = new List<EventModel>();
                foreach (var name in metadataNames.Distinct().OrderBy(n => n, StringComparer.Ordinal))
                {
                    var symbol = compilation.GetTypeByMetadataName(name);
                    if (symbol == null) continue;
                    if (EventModel.TryParse(symbol, phaseMap, diagnostics, out var model))
                        events.Add(model);
                }

                bool hasCollections = compilation.GetTypeByMetadataName("Unity.Collections.NativeQueue`1") != null;
                if (!hasCollections)
                {
                    for (int i = 0; i < events.Count; i++)
                    {
                        if (!events[i].Native) continue;
                        diagnostics.Add(Diagnostic.Create(SebDescriptors.SEB901,
                            events[i].Symbol.Locations.Length > 0 ? events[i].Symbol.Locations[0] : Location.None,
                            events[i].Symbol.Name));
                        events[i] = events[i].AsManaged();
                    }
                }

                foreach (var d in diagnostics) spc.ReportDiagnostic(d);
                if (events.Count == 0) return;

                events = events.OrderBy(e => e.FullName, StringComparer.Ordinal).ToList();

                string assemblyName = compilation.AssemblyName ?? "Unknown";
                spc.AddSource("EventBusOrchestrator.g.cs",
                    SourceText.From(EmitOrchestrator(assemblyName, events), Encoding.UTF8));

                var facadeDiagnostics = new List<Diagnostic>();
                string facade = EmitFacade(events, facadeDiagnostics);
                foreach (var d in facadeDiagnostics) spc.ReportDiagnostic(d);
                spc.AddSource("Events.g.cs", SourceText.From(facade, Encoding.UTF8));
            });

            var listenerCandidates = context.SyntaxProvider
                .CreateSyntaxProvider(
                    predicate: (node, _) => node is ClassDeclarationSyntax cds && cds.AttributeLists.Count > 0,
                    transform: (ctx, _)  => GetAutoSubscribeName(ctx))
                .Where(x => x != null);

            context.RegisterSourceOutput(
                context.CompilationProvider.Combine(listenerCandidates.Collect()),
                (spc, pair) =>
                {
                    var compilation = pair.Left;
                    if (pair.Right.IsDefaultOrEmpty) return;

                    foreach (var name in pair.Right.Distinct().OrderBy(n => n, StringComparer.Ordinal))
                    {
                        var symbol = compilation.GetTypeByMetadataName(name);
                        if (symbol == null) continue;

                        var model = ListenerModel.Build(symbol);
                        var location = symbol.Locations.Length > 0 ? symbol.Locations[0] : Location.None;

                        if (model.EventTypes.Count == 0)
                        {
                            spc.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB016, location, symbol.Name));
                            continue;
                        }

                        if (!model.IsPartial)
                        {
                            bool self = SymbolEqualityComparer.Default.Equals(model.NonPartialType, symbol);
                            spc.ReportDiagnostic(Diagnostic.Create(SebDescriptors.SEB016b, location,
                                symbol.Name,
                                self ? "it" : $"its enclosing class '{model.NonPartialType.Name}'"));
                            continue;
                        }

                        spc.AddSource(HintNameFor(name),
                            SourceText.From(EmitAutoSubscribe(model), Encoding.UTF8));
                    }
                });
        }

        private static string HintNameFor(string metadataName)
        {
            var sb = new StringBuilder("AutoSubscribe.");
            foreach (char c in metadataName)
                sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            sb.Append(".g.cs");
            return sb.ToString();
        }

        private static string EmitAutoSubscribe(ListenerModel model)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#pragma warning disable 618");

            int depth = 0;
            var ns = model.Symbol.ContainingNamespace;
            if (ns != null && !ns.IsGlobalNamespace)
            {
                sb.AppendLine($"namespace {ns.ToDisplayString()} {{");
                depth++;
            }

            var chain = new List<INamedTypeSymbol>();
            for (var t = model.Symbol.ContainingType; t != null; t = t.ContainingType) chain.Insert(0, t);
            foreach (var outer in chain)
            {
                sb.AppendLine(Indent(depth) + $"partial {KindKeyword(outer)} {NameWithArity(outer)} {{");
                depth++;
            }

            sb.AppendLine(Indent(depth) + $"partial class {NameWithArity(model.Symbol)} {{");
            depth++;

            sb.AppendLine(Indent(depth) + $"public void {ListenerModel.SubscribeMethod}() {{");
            foreach (var e in model.EventTypes)
                sb.AppendLine(Indent(depth + 1) +
                    $"global::Sanne.EventBus.EventBus<{Fq(e)}>.Subscribe(this);");
            sb.AppendLine(Indent(depth) + "}");

            sb.AppendLine(Indent(depth) + $"public void {ListenerModel.UnsubscribeMethod}() {{");
            foreach (var e in model.EventTypes)
                sb.AppendLine(Indent(depth + 1) +
                    $"global::Sanne.EventBus.EventBus<{Fq(e)}>.Unsubscribe(this);");
            sb.AppendLine(Indent(depth) + "}");

            if (model.GeneratesLifecycle)
            {
                sb.AppendLine(Indent(depth) + $"private void OnEnable() => {ListenerModel.SubscribeMethod}();");
                sb.AppendLine(Indent(depth) + $"private void OnDisable() => {ListenerModel.UnsubscribeMethod}();");
            }

            while (depth > 0) { depth--; sb.AppendLine(Indent(depth) + "}"); }
            return sb.ToString();
        }

        private static string Indent(int depth) => new string(' ', depth * 4);

        private static string KindKeyword(INamedTypeSymbol type)
            => type.TypeKind == TypeKind.Struct ? "struct" : "class";

        private static string NameWithArity(INamedTypeSymbol type)
            => type.TypeParameters.Length == 0
                ? type.Name
                : type.Name + "<" + string.Join(", ", type.TypeParameters.Select(p => p.Name)) + ">";

        private static string Fq(ISymbol symbol)
            => symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        private static string GetAutoSubscribeName(GeneratorSyntaxContext context)
        {
            var decl = (ClassDeclarationSyntax)context.Node;
            if (!(context.SemanticModel.GetDeclaredSymbol(decl) is INamedTypeSymbol symbol)) return null;
            return ListenerModel.HasAutoSubscribe(symbol) ? MetadataNameOf(symbol) : null;
        }

        private static string MetadataNameOf(INamedTypeSymbol symbol)
        {
            var parts = new List<string> { symbol.MetadataName };
            var outer = symbol.ContainingType;
            while (outer != null)
            {
                parts.Insert(0, outer.MetadataName);
                outer = outer.ContainingType;
            }
            string nested = string.Join("+", parts);

            var ns = symbol.ContainingNamespace;
            return ns != null && !ns.IsGlobalNamespace ? ns.ToDisplayString() + "." + nested : nested;
        }

        private static string EmitOrchestrator(string assemblyName, List<EventModel> events)
        {

            var grouped = events
                .GroupBy(e => (e.Tick, e.Phase))
                .OrderBy(g => g.Key.Tick)
                .ThenBy(g => g.Key.Phase)
                .ToList();

            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#pragma warning disable 618");
            sb.AppendLine("using UnityEngine;");
            sb.AppendLine("namespace Sanne.EventBus.Generated {");

            sb.AppendLine("    internal static class EventBusOrchestrator {");
            sb.AppendLine($"        private const int MaxRounds = {MaxRounds};");

            sb.AppendLine("        internal static void InitializeAll() {");
            foreach (var ev in events)
            {
                sb.AppendLine($"            global::Sanne.EventBus.EventBus<{ev.FullName}>.Clear();");
                if (ev.Native)
                    sb.AppendLine($"            global::Sanne.EventBus.JobIngress<{ev.FullName}>.Initialize();");
            }
            sb.AppendLine("        }");

            sb.AppendLine("        internal static void SweepAll(global::System.Collections.Generic.List<string> report) {");
            foreach (var ev in events)
                sb.AppendLine($"            global::Sanne.EventBus.EventBus<{ev.FullName}>.SweepDestroyed(report);");
            sb.AppendLine("        }");

            sb.AppendLine("        internal static void DisposeAll() {");
            foreach (var ev in events)
            {

                sb.AppendLine($"            global::Sanne.EventBus.EventBus<{ev.FullName}>.Clear();");
                if (ev.Native)
                    sb.AppendLine($"            global::Sanne.EventBus.JobIngress<{ev.FullName}>.Dispose();");
            }
            sb.AppendLine("        }");

            foreach (var g in grouped)
            {
                string method = FlushMethodName(g.Key.Tick, g.Key.Phase);
                sb.AppendLine($"        internal static bool {method}() {{");
                sb.AppendLine("            bool didAny = false;");
                sb.AppendLine("            for (int round = 0; round < MaxRounds; round++) {");
                sb.AppendLine("                bool any = false;");
                foreach (var ev in g.Where(e => e.Native))
                    sb.AppendLine($"                any |= global::Sanne.EventBus.JobIngress<{ev.FullName}>.Drain();");
                foreach (var ev in g)
                    sb.AppendLine($"                any |= global::Sanne.EventBus.EventBus<{ev.FullName}>.Flush();");
                sb.AppendLine("                if (!any) return didAny;");
                sb.AppendLine("                didAny = true;");
                sb.AppendLine("            }");
                sb.AppendLine($"            Debug.LogError(\"[Sanne] Phase {g.Key.Phase} ({g.Key.Tick}) did not settle after \" + MaxRounds + \" rounds. \" +");
                sb.AppendLine("                           \"There is probably a publish cycle: A -> B -> A. Open Window > Sanne > Event Bus.\");");
                sb.AppendLine("            return true;");
                sb.AppendLine("        }");
            }

            sb.AppendLine("    }");

            sb.AppendLine("    internal static class EventBusBootstrap {");
            sb.AppendLine("        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]");
            sb.AppendLine("        static void AutoRegister() {");
            foreach (var g in grouped)
            {
                sb.AppendLine($"            global::Sanne.EventBus.EventBusDriver.RegisterPhase(" +
                              $"global::Sanne.EventBus.TickSite.{g.Key.Tick}, {g.Key.Phase}, " +
                              $"EventBusOrchestrator.{FlushMethodName(g.Key.Tick, g.Key.Phase)});");
            }
            sb.AppendLine("            global::Sanne.EventBus.EventBusDriver.RegisterLifecycle(EventBusOrchestrator.InitializeAll, EventBusOrchestrator.DisposeAll);");
            sb.AppendLine("            global::Sanne.EventBus.EventBusDriver.RegisterSweep(EventBusOrchestrator.SweepAll);");
            sb.AppendLine($"            global::Sanne.EventBus.EventBusDriver.RegisterPipeline(@\"{Escape(assemblyName)}\", new global::Sanne.EventBus.EventPipelineEntry[] {{");
            foreach (var ev in events)
            {
                string storage = ev.Native ? "Native" : "Managed";
                sb.AppendLine("                new global::Sanne.EventBus.EventPipelineEntry(" +
                              $"@\"{Escape(ev.FullName)}\", @\"{Escape(MetadataNameOf(ev.Symbol))}\", " +
                              $"@\"{Escape(ev.FacadeName)}\", {ev.Phase}, " +
                              $"global::Sanne.EventBus.TickSite.{ev.Tick}, global::Sanne.EventBus.EventStorage.{storage}, " +
                              $"@\"{Escape(ev.SourceFile)}\", {ev.SourceLine}),");
            }
            sb.AppendLine("            });");
            sb.AppendLine("        }");
            sb.AppendLine("    }");

            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string FlushMethodName(TickSiteKind tick, int phase)
            => phase >= 0 ? $"Flush_{tick}_{phase}" : $"Flush_{tick}_neg{-phase}";

        private static string EmitFacade(List<EventModel> events, List<Diagnostic> diagnostics)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#pragma warning disable 618");

            foreach (var nsGroup in events.GroupBy(e => e.Namespace).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                bool hasNs = nsGroup.Key.Length > 0;
                string indent = hasNs ? "        " : "    ";
                if (hasNs) sb.AppendLine($"namespace {nsGroup.Key} {{");

                sb.AppendLine((hasNs ? "    " : "") + "public static partial class Events {");

                var used = new Dictionary<string, EventModel>(StringComparer.Ordinal);
                var dup  = new HashSet<string>(
                    nsGroup.GroupBy(e => e.FacadeName).Where(g => g.Count() > 1).Select(g => g.Key),
                    StringComparer.Ordinal);

                foreach (var ev in nsGroup.OrderBy(e => e.FullName, StringComparer.Ordinal))
                {
                    string facade = dup.Contains(ev.FacadeName) ? ev.Symbol.Name : ev.FacadeName;
                    if (used.TryGetValue(facade, out var owner))
                    {
                        diagnostics.Add(Diagnostic.Create(SebDescriptors.SEB015,
                            ev.Symbol.Locations.Length > 0 ? ev.Symbol.Locations[0] : Location.None,
                            ev.Symbol.Name, facade, owner.Symbol.Name));
                        continue;
                    }
                    used.Add(facade, ev);

                    string T = "global::" + ev.FullName;
                    sb.AppendLine($"{indent}public static class {facade} {{");
                    sb.AppendLine($"{indent}    public static void Publish(in {T} e) => global::Sanne.EventBus.EventBus<{T}>.Publish(e);");
                    sb.AppendLine($"{indent}    public static void Subscribe(global::Sanne.EventBus.IEventListener<{T}> l) => global::Sanne.EventBus.EventBus<{T}>.Subscribe(l);");
                    sb.AppendLine($"{indent}    public static void Subscribe(global::Sanne.EventBus.IEventListener<{T}> l, global::Sanne.EventBus.EventScope scope) => global::Sanne.EventBus.EventBus<{T}>.Subscribe(l, scope);");
                    sb.AppendLine($"{indent}    public static void Unsubscribe(global::Sanne.EventBus.IEventListener<{T}> l) => global::Sanne.EventBus.EventBus<{T}>.Unsubscribe(l);");
                    sb.AppendLine($"{indent}    public static void AddModifier(global::Sanne.EventBus.IEventModifier<{T}> m) => global::Sanne.EventBus.EventBus<{T}>.AddModifier(m);");
                    sb.AppendLine($"{indent}    public static void AddModifier(global::Sanne.EventBus.IEventModifier<{T}> m, global::Sanne.EventBus.EventScope scope) => global::Sanne.EventBus.EventBus<{T}>.AddModifier(m, scope);");
                    sb.AppendLine($"{indent}    public static void RemoveModifier(global::Sanne.EventBus.IEventModifier<{T}> m) => global::Sanne.EventBus.EventBus<{T}>.RemoveModifier(m);");
                    sb.AppendLine($"{indent}    public static int ListenerCount => global::Sanne.EventBus.EventBus<{T}>.Count;");
                    if (ev.Native)
                    {

                        sb.AppendLine($"{indent}    public static global::Unity.Collections.NativeQueue<{T}>.ParallelWriter AsParallelWriter() => global::Sanne.EventBus.JobIngress<{T}>.AsParallelWriter();");
                        sb.AppendLine($"{indent}    public static void AddProducer(global::Unity.Jobs.JobHandle h) => global::Sanne.EventBus.JobIngress<{T}>.AddProducer(h);");
                        sb.AppendLine($"{indent}    public static global::Unity.Jobs.JobHandle ScheduleProducer<TJob>(TJob job, global::Unity.Jobs.JobHandle deps = default) where TJob : struct, global::Unity.Jobs.IJob => global::Sanne.EventBus.JobIngress<{T}>.ScheduleProducer(job, deps);");
                        sb.AppendLine($"{indent}    public static global::Unity.Jobs.JobHandle ScheduleProducer<TJob>(TJob job, int arrayLength, int innerloopBatchCount, global::Unity.Jobs.JobHandle deps = default) where TJob : struct, global::Unity.Jobs.IJobParallelFor => global::Sanne.EventBus.JobIngress<{T}>.ScheduleProducer(job, arrayLength, innerloopBatchCount, deps);");
                    }
                    sb.AppendLine($"{indent}}}");
                }

                sb.AppendLine((hasNs ? "    " : "") + "}");
                if (hasNs) sb.AppendLine("}");
            }
            return sb.ToString();
        }

        private static string Escape(string s) => s.Replace("\"", "\"\"");

        private static string GetMetadataName(GeneratorSyntaxContext context)
        {
            var structDecl = (StructDeclarationSyntax)context.Node;
            if (!(context.SemanticModel.GetDeclaredSymbol(structDecl) is INamedTypeSymbol symbol))
                return null;

            bool isEvent = false;
            foreach (var ad in symbol.GetAttributes())
            {
                if (ad.AttributeClass?.ToDisplayString() == "Sanne.EventBus.EventAttribute")
                {
                    isEvent = true;
                    break;
                }
            }
            if (!isEvent) return null;

            var parts = new List<string> { symbol.MetadataName };
            var outer = symbol.ContainingType;
            while (outer != null)
            {
                parts.Insert(0, outer.MetadataName);
                outer = outer.ContainingType;
            }
            string nested = string.Join("+", parts);

            var ns = symbol.ContainingNamespace;
            return ns != null && !ns.IsGlobalNamespace ? ns.ToDisplayString() + "." + nested : nested;
        }
    }
}
