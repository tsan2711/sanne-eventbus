using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

const string AttrSource = @"
using System;
namespace Sanne.EventBus
{
    public enum EventStorage { Managed = 0, Native = 1 }
    public enum EventPhase { Default = 500 }

    [AttributeUsage(AttributeTargets.Enum)]
    public sealed class EventPhaseSetAttribute : Attribute { }

    public enum TickSite { EarlyUpdate, FixedUpdate, Update, LateUpdate }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TickAttribute : Attribute
    {
        public TickSite Site { get; }
        public TickAttribute(TickSite site) { Site = site; }
    }

    [AttributeUsage(AttributeTargets.Struct)]
    public sealed class EventAttribute : Attribute
    {
        public EventAttribute() { }
        public EventAttribute(object phase, EventStorage storage = EventStorage.Managed) { }
        public EventAttribute(int phase, EventStorage storage = EventStorage.Managed) { }
        public EventAttribute(EventPhase phase, EventStorage storage = EventStorage.Managed) { }
    }
}";

const string UserSource = @"
using Sanne.EventBus;
namespace Game
{
    [EventPhaseSet]
    public enum GamePhase
    {
        [Tick(TickSite.EarlyUpdate)] Input   = 0,
        [Tick(TickSite.FixedUpdate)] Combat  = 20,
        [Tick(TickSite.LateUpdate)]  AudioUI = 50,
    }

    [Event]                                              public struct Tier0Event { public int A; }
    [Event(GamePhase.Combat)]                            public struct EnumEvent  { public int A; }
    [Event(GamePhase.Input)]                             public struct ZeroPhaseEvent { public int A; }
    [Event(GamePhase.Combat, EventStorage.Native)]       public struct EnumNative { public int A; }
    [Event(30)]                                          public struct IntEvent   { public int A; }
    [Event(EventPhase.Default)]                          public struct BuiltinEvent { public int A; }
}";

var refs = ImmutableArray.Create<MetadataReference>(
    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
    MetadataReference.CreateFromFile(Path.Combine(
        Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")));

var opts = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);

var attrComp = CSharpCompilation.Create("Sanne", new[] { CSharpSyntaxTree.ParseText(AttrSource) }, refs, opts);
var attrMs = new MemoryStream();
Report("attribute assembly", attrComp.Emit(attrMs));
attrMs.Position = 0;
var attrRef = MetadataReference.CreateFromStream(attrMs);

var userComp = CSharpCompilation.Create("Game",
    new[] { CSharpSyntaxTree.ParseText(UserSource) }, refs.Add(attrRef), opts);
var userMs = new MemoryStream();
var userResult = userComp.Emit(userMs);
Report("user assembly  [0.A.1 compiles]", userResult);
if (!userResult.Success) return 1;

Console.WriteLine("\n--- 0.A.2  SOURCE symbols ---");
DumpEvents(userComp.GlobalNamespace.GetNamespaceMembers().First(n => n.Name == "Game"));

userMs.Position = 0;
var consumer = CSharpCompilation.Create("Consumer",
    new[] { CSharpSyntaxTree.ParseText("class C {}") },
    refs.Add(attrRef).Add(MetadataReference.CreateFromStream(userMs)), opts);
var gameNs = consumer.GlobalNamespace.GetNamespaceMembers().FirstOrDefault(n => n.Name == "Game");
Console.WriteLine("\n--- 0.A.4  METADATA symbols (cross-assembly, §5.3) ---");
if (gameNs is null) { Console.WriteLine("  FAIL: namespace not visible from metadata"); return 1; }
DumpEvents(gameNs);

Console.WriteLine("\n--- 0.A.5  [EventPhaseSet] enum member -> tick (PhaseMap input) ---");
foreach (var ns in new[] { userComp.GlobalNamespace.GetNamespaceMembers().First(n => n.Name == "Game"), gameNs })
{
    var origin = SymbolEqualityComparer.Default.Equals(ns.ContainingAssembly, userComp.Assembly) ? "source  " : "metadata";
    var phaseEnum = ns.GetTypeMembers().First(t => t.Name == "GamePhase");
    var isSet = phaseEnum.GetAttributes().Any(a => a.AttributeClass?.Name == "EventPhaseSetAttribute");
    Console.WriteLine($"  [{origin}] GamePhase  [EventPhaseSet]={isSet}");
    foreach (var f in phaseEnum.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
    {
        var tick = f.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "TickAttribute");
        var site = tick?.ConstructorArguments[0];
        Console.WriteLine($"      {f.Name,-8} = {f.ConstantValue,-4} tick={site?.Type?.Name}.{EnumName(site)}");
    }
}

Console.WriteLine("\nSPIKE 0.A: PASS");
return 0;

static void Report(string what, Microsoft.CodeAnalysis.Emit.EmitResult r)
{
    Console.WriteLine($"{what}: {(r.Success ? "COMPILES" : "FAILED")}");
    foreach (var d in r.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning))
        Console.WriteLine($"    {d.Id} {d.GetMessage()}");
}

static void DumpEvents(INamespaceSymbol ns)
{
    foreach (var t in ns.GetTypeMembers().Where(t => t.TypeKind == TypeKind.Struct))
    {
        var a = t.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "EventAttribute");
        if (a is null) continue;
        if (a.ConstructorArguments.Length == 0) { Console.WriteLine($"  {t.Name,-12} -> no args (tier 0)"); continue; }

        var p = a.ConstructorArguments[0];

        var enumType = p.Kind == TypedConstantKind.Enum ? p.Type!.ToDisplayString() : "(not an enum)";
        var raw = p.Value;
        var storage = a.ConstructorArguments.Length > 1 ? EnumName(a.ConstructorArguments[1]) : "Managed(default)";
        Console.WriteLine($"  {t.Name,-12} -> kind={p.Kind,-8} type={enumType,-24} value={raw,-4} storage={storage}");
    }
}

static string EnumName(TypedConstant? c)
{
    if (c is null || c.Value.Value is null) return "?";
    var tc = c.Value;
    if (tc.Type is INamedTypeSymbol { TypeKind: TypeKind.Enum } e)
    {
        var m = e.GetMembers().OfType<IFieldSymbol>()
            .FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, tc.Value));
        if (m != null) return m.Name;
    }
    return tc.Value.ToString()!;
}
