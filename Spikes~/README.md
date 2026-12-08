# Spikes and harnesses

The `~` suffix keeps Unity from importing this folder. None of it is product code — it is the
tooling that proves the parts of the package a Unity test cannot reach: the Roslyn generator and
analyzers, and two claims about the platform the design rests on.

## Spike 5 — analyzer and generator harness

The one that matters day to day. **Run it after any change to `SourceGenerators~/`.**

```
cd Spike5_AnalyzerHarness
dotnet run
```

It compiles a fake Unity runtime (`EventBus<T>`, `MonoBehaviour`, the attributes, VContainer's
tick interfaces) plus a case per diagnostic, runs the generator, then runs the analyzers **against
the post-generator compilation** — so generated code that would not compile fails the harness
rather than surfacing in someone's editor.

Each case asserts an exact diagnostic set, positive and negative. The negative cases are the
valuable half: a SEB019 that fires on a lambda inside `LateUpdate` is the kind of false positive
that gets an analyzer switched off for good, and that case caught exactly that during beta.3.

`snapshot.golden` is a golden file of the generated output. A diff means the generator changed
its emission; read it, and if the change is intended, update the file in the same commit.

Expected: `SPIKE 5: PASS` and a case count.

`AnalyzerLoadCanary.cs` goes into a Unity project to confirm the shipped `Sanne.EventBus.Generators.dll`
is actually loaded by the compiler there — a generator that silently fails to load looks exactly
like a generator with nothing to say.

## Spike 0.A — `object` parameter in an attribute

```
cd Spike0A_AttributeObjectParam
dotnet run
```

`[Event(SomeEnum.X)]` takes its phase as `object` so any user enum works. This compiles an
attribute assembly plus a user assembly in memory and reads the `TypedConstant` back from **both**
sides: a symbol from source, and a symbol from metadata (an already-referenced assembly). The
second is the one the phase map depends on — it is how phases stay comparable across assemblies.

Expected: `SPIKE 0.A: PASS`, with every `[Event(SomeEnum.X)]` line showing `kind=Enum` and a
`type=` matching the user's enum name.

`Il2cppProbe.cs` is the third part: drop it into a Unity project and build IL2CPP to confirm an
attribute with an `object` parameter holding a user-defined enum does not break AOT.

## Spike 0.B — PlayerLoop in the editor

`PlayerLoopSpike.cs` is a PlayMode test. Copy it into the `Assets/` of a Unity project that has
the Test Framework, then:

```
Unity -batchmode -nographics -projectPath <proj> -runTests -testPlatform PlayMode \
      -testResults results.xml -logFile run.log
```

> **Do not add `-quit`.** It makes Unity exit before the tests run, and you get exit code 0 with
> a results file that does not exist — the exact kind of silence this package is built against.

Expected: 5/5 pass.

Four traps this harness fell into, written down so the next one does not:

1. **A batchmode frame is about 1 ms.** "Run N frames" is not enough wall time for a 20 ms physics
   step. Any `FixedUpdate` test has to wait on *elapsed real time* and assert `> 0`, or
   `AreEqual(0, 0)` passes while measuring nothing.
2. **`EditorApplication.isPaused` takes effect at the end of the running frame.** That frame still
   completes, legitimately. Take the baseline *after* the pause has settled, not at the assignment.
3. **Every trace write site must be gated by the same switch.** The PlayerLoop node checked
   `_tracing`, but `LateWriter.LateUpdate` initially checked only `Sink != null`, so it kept
   appending hundreds of entries after the trace window closed and the trace looked like **one
   enormous frame**. The symptom was a failing order assert somewhere with nothing to do with order.
4. **Comparing indices across a multi-frame trace is meaningless.** Split the trace on the
   frame-open marker (`early`) and check order *within* each frame.
