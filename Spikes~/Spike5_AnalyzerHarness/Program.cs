using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Sanne.EventBus.Generators;

const string RuntimeSource = @"
using System;
namespace Sanne.EventBus
{
    public enum EventStorage { Managed = 0, Native = 1 }
    public enum EventPhase { Default = 500 }
    public enum TickSite { EarlyUpdate, FixedUpdate, Update, LateUpdate }

    [AttributeUsage(AttributeTargets.Enum)]
    public sealed class EventPhaseSetAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TickAttribute : Attribute { public TickAttribute(TickSite site) { } }

    [AttributeUsage(AttributeTargets.Struct)]
    public sealed class EventAttribute : Attribute
    {
        public EventAttribute() { }
        public EventAttribute(object phase, EventStorage storage = EventStorage.Managed) { }
        public EventAttribute(EventPhase phase, EventStorage storage = EventStorage.Managed) { }
        public EventAttribute(int phase, EventStorage storage = EventStorage.Managed) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class EventModifierAttribute : Attribute { public EventModifierAttribute(int order) { } }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AutoSubscribeAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class ListenerOrderAttribute : Attribute { public ListenerOrderAttribute(int order) { } }

    public interface IEventListener<T> where T : struct { void OnEvent(in T e); }
    public interface IEventModifier<T> where T : struct { void Modify(ref T e); }

    public sealed class EventScope : IDisposable
    {
        public EventScope(int capacity = 8) { }
        public bool IsDisposed => false;
        public int Count => 0;
        public void Dispose() { }
    }

    public static class EventBus<T> where T : struct
    {
        public static void Publish(T e) { }
        public static void Subscribe(IEventListener<T> l) { }
        public static void Subscribe(IEventListener<T> l, EventScope scope) { }
        public static void Unsubscribe(IEventListener<T> l) { }
        public static void AddModifier(IEventModifier<T> m) { }
        public static void AddModifier(IEventModifier<T> m, EventScope scope) { }
        public static void RemoveModifier(IEventModifier<T> m) { }
        public static void Clear() { }
        public static bool Flush() => false;
        public static int SweepDestroyed(System.Collections.Generic.List<string> report = null) => 0;
        public static int Count => 0;
    }

    public readonly struct EventPipelineEntry
    {
        public EventPipelineEntry(string fullName, string metadataName, string facadeName, int phase,
                                  TickSite tick, EventStorage storage, string file, int line) { }
    }

    public static class EventBusDriver
    {
        public static void RegisterPhase(TickSite tick, int phase, Func<bool> flush) { }
        public static void RegisterLifecycle(Action onInitialize, Action onDispose) { }
        public static void RegisterSweep(Action<System.Collections.Generic.List<string>> sweep) { }
        public static int Sweep() => 0;
        public static void RegisterPipeline(string assemblyName, EventPipelineEntry[] entries) { }
    }
}

namespace UnityEngine
{
    public enum RuntimeInitializeLoadType { AfterAssembliesLoaded, BeforeSceneLoad }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type) { }
    }

    public static class Debug { public static void LogError(object message) { } }

    public class MonoBehaviour { }
}

namespace VContainer.Unity
{
    public interface ITickable { void Tick(); }
    public interface IFixedTickable { void FixedTick(); }
    public interface ILateTickable { void LateTick(); }
}";

var cases = new (string Name, string Source, string[] ExpectIds)[]
{
    ("SEB001_pos_listener_without_event_attr", @"
using Sanne.EventBus;
public struct Bare { public int X; }
class L : IEventListener<Bare> { public void OnEvent(in Bare e) { } }",
        new[] { "SEB001" }),

    ("SEB001_neg_with_attr", @"
using Sanne.EventBus;
[Event] public struct Marked { public int X; }
class L : IEventListener<Marked> { public void OnEvent(in Marked e) { } }",
        Array.Empty<string>()),

    ("SEB008_pos_backward_publish", @"
using Sanne.EventBus;
[Event(50)] public struct HighEvent { public int X; }
[Event(20)] public struct LowEvent { public int X; }
class L : IEventListener<HighEvent>
{
    public void OnEvent(in HighEvent e) => EventBus<LowEvent>.Publish(new LowEvent());
}",
        new[] { "SEB008" }),

    ("SEB008_neg_same_phase_is_fine_due_to_cascade", @"
using Sanne.EventBus;
[Event(50)] public struct AEvent { public int X; }
[Event(50)] public struct BEvent { public int X; }
class L : IEventListener<AEvent>
{
    public void OnEvent(in AEvent e) => EventBus<BEvent>.Publish(new BEvent());
}",
        Array.Empty<string>()),

    ("SEB008_neg_forward_publish", @"
using Sanne.EventBus;
[Event(10)] public struct EarlyEvent { public int X; }
[Event(90)] public struct LateEvent { public int X; }
class L : IEventListener<EarlyEvent>
{
    public void OnEvent(in EarlyEvent e) => EventBus<LateEvent>.Publish(new LateEvent());
}",
        Array.Empty<string>()),

    ("SEB012_pos_modifier_publishes", @"
using Sanne.EventBus;
[Event] public struct DmgEvent { public int X; }
[Event] public struct FxEvent { public int X; }
[EventModifier(0)]
class Shield : IEventModifier<DmgEvent>
{
    public void Modify(ref DmgEvent e) { e.X -= 1; EventBus<FxEvent>.Publish(new FxEvent()); }
}",
        new[] { "SEB012" }),

    ("SEB012_neg_pure_modifier", @"
using Sanne.EventBus;
[Event] public struct Dmg2Event { public int X; }
[EventModifier(0)]
class Armor : IEventModifier<Dmg2Event>
{
    public void Modify(ref Dmg2Event e) => e.X /= 2;
}",
        Array.Empty<string>()),

    ("SEB013_pos_mutation_in_listener", @"
using Sanne.EventBus;
[Event] public struct MutEvent { public int X; }
class L : IEventListener<MutEvent>
{
    public void OnEvent(in MutEvent e) { e.X = 5; }
}",
        new[] { "SEB013" }),

    ("SEB013_neg_read_only_listener", @"
using Sanne.EventBus;
[Event] public struct ReadEvent { public int X; }
class L : IEventListener<ReadEvent>
{
    int _sum;
    public void OnEvent(in ReadEvent e) { _sum += e.X; }
}",
        Array.Empty<string>()),

    ("SEB901_pos_native_without_collections_ref", @"
using Sanne.EventBus;
[Event(0, EventStorage.Native)] public struct OrphanNativeEvent { public int X; }",
        new[] { "SEB901" }),

    ("SEB005_pos_native_with_reference_field", @"
using Sanne.EventBus;
[Event(0, EventStorage.Native)] public struct BadNativeEvent { public string Name; }",
        new[] { "SEB005" }),

    ("SEB011_pos_oversized_event", @"
using Sanne.EventBus;
[Event]
public struct FatEvent
{
    public long A, B, C, D, E, F, G, H, I;
}",
        new[] { "SEB011" }),

    ("SEB015_pos_facade_name_collision", @"
using Sanne.EventBus;
public class Holder1 { [Event] public struct Inner { public int X; } }
public class Holder2 { [Event] public struct Inner { public int X; } }",
        new[] { "SEB015" }),

    ("SEB015_neg_suffix_fallback_resolves", @"
using Sanne.EventBus;
[Event] public struct Coin { public int X; }
[Event] public struct CoinEvent { public int X; }",
        Array.Empty<string>()),

    ("SEB016_pos_autosubscribe_without_listener", @"
using Sanne.EventBus;
[AutoSubscribe] public partial class NotAListener { }",
        new[] { "SEB016" }),

    ("SEB016_pos_autosubscribe_not_partial", @"
using Sanne.EventBus;
[Event] public struct PingEvent { public int X; }
[AutoSubscribe] public class Sealed1 : IEventListener<PingEvent>
{
    public void OnEvent(in PingEvent e) { }
}",
        new[] { "SEB016" }),

    ("SEB017_pos_poco_never_subscribes", @"
using Sanne.EventBus;
[Event] public struct LootEvent { public int X; }
[AutoSubscribe] public partial class LootService : IEventListener<LootEvent>
{
    public void OnEvent(in LootEvent e) { }
}",
        new[] { "SEB017" }),

    ("SEB018_pos_poco_subscribe_without_unsubscribe", @"
using Sanne.EventBus;
[Event] public struct ChestEvent { public int X; }
[AutoSubscribe] public partial class ChestService : IEventListener<ChestEvent>
{
    public void OnEvent(in ChestEvent e) { }
    public void Start() { SubscribeEvents(); }
}",
        new[] { "SEB018" }),

    ("SEB017_neg_poco_balanced_via_startable", @"
using Sanne.EventBus;
[Event] public struct SpellEvent { public int X; }
[AutoSubscribe] public partial class SpellService : IEventListener<SpellEvent>
{
    public void OnEvent(in SpellEvent e) { }
    public void Start()   { SubscribeEvents(); }
    public void Dispose() { UnsubscribeEvents(); }
}",
        Array.Empty<string>()),

    ("SEB017_neg_monobehaviour_lifecycle_is_generated", @"
using Sanne.EventBus;
using UnityEngine;
[Event] public struct HitEvent { public int X; }
[AutoSubscribe] public partial class HitView : MonoBehaviour, IEventListener<HitEvent>
{
    public void OnEvent(in HitEvent e) { }
}",
        Array.Empty<string>()),

    ("SEB018_pos_monobehaviour_with_own_onenable", @"
using Sanne.EventBus;
using UnityEngine;
[Event] public struct BeatEvent { public int X; }
[AutoSubscribe] public partial class BeatView : MonoBehaviour, IEventListener<BeatEvent>
{
    public void OnEvent(in BeatEvent e) { }
    void OnEnable() { SubscribeEvents(); }
}",
        new[] { "SEB018" }),

    ("SEB019_pos_lateupdate_publishes_into_update_phase", @"
using Sanne.EventBus;
using UnityEngine;
[EventPhaseSet]
public enum ShotPhases { [Tick(TickSite.Update)] Combat = 100 }
[Event(ShotPhases.Combat)] public struct ShotEvent { public int X; }
public class Weapon : MonoBehaviour
{
    void LateUpdate() { EventBus<ShotEvent>.Publish(new ShotEvent()); }
}",
        new[] { "SEB019" }),

    ("SEB019_neg_update_publishes_into_update_phase", @"
using Sanne.EventBus;
using UnityEngine;
[EventPhaseSet]
public enum OkPhases { [Tick(TickSite.Update)] Combat = 100 }
[Event(OkPhases.Combat)] public struct OkShotEvent { public int X; }
public class OkWeapon : MonoBehaviour
{
    void Update() { EventBus<OkShotEvent>.Publish(new OkShotEvent()); }
}",
        Array.Empty<string>()),

    ("SEB019_neg_fixedupdate_publishes_into_later_phase", @"
using Sanne.EventBus;
using UnityEngine;
[EventPhaseSet]
public enum FwdPhases { [Tick(TickSite.LateUpdate)] Late = 100 }
[Event(FwdPhases.Late)] public struct FwdEvent { public int X; }
public class FwdMover : MonoBehaviour
{
    void FixedUpdate() { EventBus<FwdEvent>.Publish(new FwdEvent()); }
}",
        Array.Empty<string>()),

    ("SEB019_pos_vcontainer_late_tickable", @"
using Sanne.EventBus;
using VContainer.Unity;
[EventPhaseSet]
public enum SvcPhases { [Tick(TickSite.Update)] Sim = 100 }
[Event(SvcPhases.Sim)] public struct SimEvent { public int X; }
public class HeatService : ILateTickable
{
    public void LateTick() { EventBus<SimEvent>.Publish(new SimEvent()); }
}",
        new[] { "SEB019" }),

    ("SEB019_neg_vcontainer_tickable_same_site", @"
using Sanne.EventBus;
using VContainer.Unity;
[EventPhaseSet]
public enum SvcOkPhases { [Tick(TickSite.Update)] Sim = 100 }
[Event(SvcOkPhases.Sim)] public struct SimOkEvent { public int X; }
public class ProximityService : ITickable
{
    public void Tick() { EventBus<SimOkEvent>.Publish(new SimOkEvent()); }
}",
        Array.Empty<string>()),

    ("SEB019_neg_unknown_site_stays_silent", @"
using Sanne.EventBus;
using UnityEngine;
[EventPhaseSet]
public enum HelperPhases { [Tick(TickSite.Update)] Combat = 100 }
[Event(HelperPhases.Combat)] public struct HelperEvent { public int X; }
public class Helper : MonoBehaviour
{
    public void Fire() { EventBus<HelperEvent>.Publish(new HelperEvent()); }
    void LateUpdate() { Fire(); }
}",
        Array.Empty<string>()),

    ("SEB019_neg_lambda_inside_lateupdate_stays_silent", @"
using System;
using Sanne.EventBus;
using UnityEngine;
[EventPhaseSet]
public enum LambdaPhases { [Tick(TickSite.Update)] Combat = 100 }
[Event(LambdaPhases.Combat)] public struct LambdaEvent { public int X; }
public class Deferred : MonoBehaviour
{
    Action _pending;
    void LateUpdate() { _pending = () => EventBus<LambdaEvent>.Publish(new LambdaEvent()); }
}",
        Array.Empty<string>()),

    ("SEB020_pos_listenerorder_on_non_listener", @"
using Sanne.EventBus;
[ListenerOrder(10)] public class NotListening { }",
        new[] { "SEB020" }),

    ("SEB020_neg_listenerorder_on_listener", @"
using Sanne.EventBus;
[Event] public struct OrderedEvent { public int X; }
[ListenerOrder(10)] public class Ordered : IEventListener<OrderedEvent>
{
    public void OnEvent(in OrderedEvent e) { }
}",
        Array.Empty<string>()),

    ("SEB021_pos_mono_subscribes_never_unsubscribes", @"
using Sanne.EventBus;
using UnityEngine;
[Event] public struct TickEvent { public int X; }
public class Leaky : MonoBehaviour, IEventListener<TickEvent>
{
    void OnEnable() { EventBus<TickEvent>.Subscribe(this); }
    public void OnEvent(in TickEvent e) { }
}",
        new[] { "SEB021" }),

    ("SEB021_neg_mono_unsubscribes_in_ondisable", @"
using Sanne.EventBus;
using UnityEngine;
[Event] public struct TickEvent { public int X; }
public class Tidy : MonoBehaviour, IEventListener<TickEvent>
{
    void OnEnable()  { EventBus<TickEvent>.Subscribe(this); }
    void OnDisable() { EventBus<TickEvent>.Unsubscribe(this); }
    public void OnEvent(in TickEvent e) { }
}",
        Array.Empty<string>()),

    ("SEB021_neg_plain_service_is_not_a_monobehaviour", @"
using Sanne.EventBus;
[Event] public struct TickEvent { public int X; }
public class Service : IEventListener<TickEvent>
{
    public void Start() { EventBus<TickEvent>.Subscribe(this); }
    public void OnEvent(in TickEvent e) { }
}",
        Array.Empty<string>()),

    ("SEB021_neg_never_subscribes_itself", @"
using Sanne.EventBus;
using UnityEngine;
[Event] public struct TickEvent { public int X; }
public class Passive : MonoBehaviour, IEventListener<TickEvent>
{
    public void OnEvent(in TickEvent e) { }
}",
        Array.Empty<string>()),

    ("SEB021_neg_unsubscribe_through_helper_in_same_class", @"
using Sanne.EventBus;
using UnityEngine;
[Event] public struct TickEvent { public int X; }
public class Indirect : MonoBehaviour, IEventListener<TickEvent>
{
    void OnEnable()  { EventBus<TickEvent>.Subscribe(this); }
    void OnDisable() { Detach(); }
    void Detach()    { EventBus<TickEvent>.Unsubscribe(this); }
    public void OnEvent(in TickEvent e) { }
}",
        Array.Empty<string>()),

    ("SEB021_neg_unsubscribe_through_base_class_helper", @"
using Sanne.EventBus;
using UnityEngine;
[Event] public struct TickEvent { public int X; }
public abstract class ListenerBase : MonoBehaviour
{
    protected void Detach(IEventListener<TickEvent> l) { EventBus<TickEvent>.Unsubscribe(l); }
}
public class Derived : ListenerBase, IEventListener<TickEvent>
{
    void OnEnable()  { EventBus<TickEvent>.Subscribe(this); }
    void OnDisable() { Detach(this); }
    public void OnEvent(in TickEvent e) { }
}",
        Array.Empty<string>()),

    ("SEB021_neg_scoped_subscription_is_balanced", @"
using System;
using Sanne.EventBus;
using UnityEngine;
[Event] public struct ScopedEvent { public int X; }
public class ScopedListener : MonoBehaviour, IEventListener<ScopedEvent>
{
    EventScope _scope;
    void OnEnable()  { _scope = new EventScope(); EventBus<ScopedEvent>.Subscribe(this, _scope); }
    void OnDisable() { _scope.Dispose(); }
    public void OnEvent(in ScopedEvent e) { }
}",
        Array.Empty<string>()),

    ("SEB021_neg_spawner_scopes_someone_elses_subscription", @"
using System;
using Sanne.EventBus;
using UnityEngine;
[Event] public struct SpawnedEvent { public int X; }
public class Spawned : MonoBehaviour, IEventListener<SpawnedEvent>
{
    public void OnEvent(in SpawnedEvent e) { }
}
public class Spawner : MonoBehaviour
{
    EventScope _scope = new EventScope();
    void Adopt(Spawned s) { EventBus<SpawnedEvent>.Subscribe(s, _scope); }
    void OnDestroy() { _scope.Dispose(); }
}",
        Array.Empty<string>()),

    ("SEB010_pos_nonmonotonic_phaseset", @"
using Sanne.EventBus;
[EventPhaseSet]
public enum BadPhases
{
    [Tick(TickSite.Update)]      First  = 0,
    [Tick(TickSite.FixedUpdate)] Second = 10,
}
[Event(BadPhases.First)] public struct PhasedEvent { public int X; }",
        new[] { "SEB010" }),
};

var refs = ImmutableArray.Create<MetadataReference>(
    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
    MetadataReference.CreateFromFile(Path.Combine(
        Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")));

var opts = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
int failed = 0;

foreach (var (name, source, expectIds) in cases)
{
    var compilation = CSharpCompilation.Create("Case_" + name,
        new[] { CSharpSyntaxTree.ParseText(RuntimeSource), CSharpSyntaxTree.ParseText(source) },
        refs, opts);

    var generated = CSharpGeneratorDriver.Create(new EventBusGeneratorV2())
        .RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var genDiagnostics);

    var analyzed = (CSharpCompilation)outputCompilation;

    var compileErrors = analyzed.GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error && !d.Id.StartsWith("SEB"))
        .Where(d => d.Id != "CS8331" && d.Id != "CS8332")
        .ToList();
    if (compileErrors.Count > 0)
    {
        Console.WriteLine($"HARNESS BUG {name}: {compileErrors[0]}");
        failed++;
        continue;
    }

    var analyzerDiags = (await analyzed
        .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new EventBusAnalyzers()))
        .GetAnalyzerDiagnosticsAsync()).Select(d => d.Id).OrderBy(x => x).ToArray();

    var generatorDiags = genDiagnostics.Select(d => d.Id).ToArray();
    var all = analyzerDiags.Concat(generatorDiags).Distinct().OrderBy(x => x).ToArray();
    var expected = expectIds.Distinct().OrderBy(x => x).ToArray();

    bool ok = expected.All(all.Contains) && all.All(id => expected.Contains(id) || id == "SEB011");
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}  expected=[{string.Join(",", expected)}] got=[{string.Join(",", all)}]");
    if (!ok) failed++;
}

const string SnapshotSource = @"
using Sanne.EventBus;
using UnityEngine;
namespace Snap
{
    [EventPhaseSet]
    public enum SnapPhases { [Tick(TickSite.FixedUpdate)] Physics = 10 }

    [Event] public struct PlainEvent { public int X; }
    [Event(SnapPhases.Physics)] public struct PhasedEvent { public int X; }

    public static class Outer
    {
        [Event] public struct NestedEvent { public int X; }
    }

    [AutoSubscribe]
    public partial class SnapView : MonoBehaviour, IEventListener<PlainEvent>, IEventListener<PhasedEvent>
    {
        public void OnEvent(in PlainEvent e) { }
        public void OnEvent(in PhasedEvent e) { }
    }

    [AutoSubscribe]
    public partial class SnapService : IEventListener<PlainEvent>
    {
        public void OnEvent(in PlainEvent e) { }
        public void Start()   { SubscribeEvents(); }
        public void Dispose() { UnsubscribeEvents(); }
    }
}";

var snapCompilation = CSharpCompilation.Create("SnapshotAssembly",
    new[] { CSharpSyntaxTree.ParseText(RuntimeSource), CSharpSyntaxTree.ParseText(SnapshotSource) },
    refs, opts);

var runResult = CSharpGeneratorDriver.Create(new EventBusGeneratorV2())
    .RunGenerators(snapCompilation).GetRunResult();
var actual = string.Join("\n", runResult.Results[0].GeneratedSources
    .OrderBy(g => g.HintName, StringComparer.Ordinal)
    .Select(g => $"==== {g.HintName} ====\n{g.SourceText}"))
    .Replace("\r\n", "\n").TrimEnd() + "\n";

var goldenPath = Environment.GetEnvironmentVariable("SNAPSHOT_GOLDEN")
                 ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "snapshot.golden");
goldenPath = Path.GetFullPath(goldenPath);

if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOT") == "1")
{
    File.WriteAllText(goldenPath, actual);
    Console.WriteLine($"PASS snapshot (updated {goldenPath})");
}
else if (!File.Exists(goldenPath))
{
    Console.WriteLine($"FAIL snapshot: golden file missing at {goldenPath} — run with UPDATE_SNAPSHOT=1");
    failed++;
}
else
{
    var golden = File.ReadAllText(goldenPath).Replace("\r\n", "\n");
    if (golden == actual) Console.WriteLine("PASS snapshot (orchestrator + facade + manifest)");
    else
    {
        var gl = golden.Split('\n'); var al = actual.Split('\n');
        int line = 0;
        while (line < Math.Min(gl.Length, al.Length) && gl[line] == al[line]) line++;
        Console.WriteLine($"FAIL snapshot: first difference at line {line + 1}");
        Console.WriteLine($"  golden: {(line < gl.Length ? gl[line] : "<eof>")}");
        Console.WriteLine($"  actual: {(line < al.Length ? al[line] : "<eof>")}");
        failed++;
    }
}

Console.WriteLine(failed == 0 ? "\nSPIKE 5: PASS" : $"\nSPIKE 5: {failed} FAILURES");
return failed == 0 ? 0 : 1;

