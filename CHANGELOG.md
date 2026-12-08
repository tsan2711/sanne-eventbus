# Changelog

All notable changes to this package are documented here. Format follows
[Keep a Changelog](https://keepachangelog.com); versions follow semver.

## [2.0.0-beta.5] — 2026-09-26

**Đổi tên toàn bộ: Zenith → Sanne.** Package chuyển vào repo thư viện chung
`tsan2711/sanne-kit` (cạnh csvdata, uilayers, platform). Đây là thay đổi phá vỡ với mọi project đang dùng beta.4 hoặc
sớm hơn — xem MIGRATION.md.

### Changed — BREAKING
- Package id `com.zenith.eventbus` → **`com.sanne.eventbus`**. Cài lại từ git URL mới; Package
  Manager coi đây là package khác, không tự nâng cấp được.
- Assembly và namespace `ZenithEventBus` → **`Sanne.EventBus`**. Đổi mọi `using ZenithEventBus;`
  thành `using Sanne.EventBus;`. Assembly `ZenithEventBus.Editor` / `.TestSupport` đổi tương ứng;
  asmdef nào tham chiếu chúng phải sửa danh sách `references`.
- Tiền tố chẩn đoán `ZEB` → **`SEB`**, giữ nguyên số: `ZEB021` là `SEB021`. Mọi
  `#pragma warning disable ZEBxxx` và mục trong `.globalconfig` / rule set phải đổi theo, nếu không
  cảnh báo sẽ bật lại. Số mã không đổi ý nghĩa, nên đổi tiền tố là đủ.
- `ZenithTest` → **`SanneTest`** (cùng API).
- `ZenithListenerLeakException` → **`SanneListenerLeakException`**.
- Node PlayerLoop đổi tên (`ZenithEarlyUpdate` → `SanneEarlyUpdate`, …). Chỉ ảnh hưởng code tự dò
  PlayerLoop theo tên node.
- Analyzer DLL `MyGameGenerators.dll` → **`Sanne.EventBus.Generators.dll`** (tên placeholder cũ đã
  bị thay). Assembly name và namespace đổi theo; `link.xml` trỏ sang `Sanne.EventBus`.

### Fixed
- `documentationUrl` / `changelogUrl` / `licensesUrl` trong package.json trước đây trỏ tới
  `github.com/zenith/eventbus` — một repo không tồn tại. Nay trỏ đúng repo thật.

Ngoài phần đổi tên, không có thay đổi hành vi nào so với nội dung dưới đây.

---

No breaking changes, unless code depended on `AddModifier` throwing mid-flush — it now defers
instead. Everything here is about lifetimes the compile-time net cannot see: subscriptions that leak
one more copy per scene load/unload cycle, and registrations made from inside a flush by an object
that never knew it was inside one.

### Added
- **Sweep on scene unload.** `EventBusDriver` now hooks `SceneManager.sceneUnloaded` and walks every
  registered bus for listeners and modifiers that are destroyed `UnityEngine.Object`s, detaches them,
  and logs one consolidated error naming every leaking event/type pair. This is the release-build
  half of what SEB021 does at compile time. It is deliberately **not** the per-event check that
  beta.4 refused to pay for: cost is O(listeners) once per unload, not per listener per event, so it
  ships in every configuration. Scene unload is the trigger because it is the one moment a whole
  batch of objects is known to have died; `EventBusDriver.Sweep()` runs the same pass on demand.
  There is no periodic or amortized sweep — every trigger the bus has stays a deterministic point
  the caller can name. For a pool, prefer an `EventScope` per pooled object over calling `Sweep()`:
  the pool already knows the exact moment an object comes back, and `Destroy()` is deferred to the
  end of the frame anyway, so a sweep right after it finds nothing.
  `EventBus<T>.SweepDestroyed(report)` sweeps one bus. Safe to call from inside a listener — it
  routes through the same deferred-unsubscribe path as `Unsubscribe`. Generated
  `EventBusOrchestrator.SweepAll` enumerates the assembly's events and is registered by the
  bootstrap, so no user wiring is needed.
- **`EventScope`** — an `IDisposable` that owns a set of subscriptions across any number of event
  types. `Events.X.Subscribe(listener, scope)` and `Events.X.AddModifier(modifier, scope)` attach and
  record the undo; `scope.Dispose()` detaches everything in reverse order, once, containing any
  exception. This covers what SEB021 explicitly declines to guess about: a spawner or registry that
  subscribes objects it does not own, and plain C# services with no Unity lifecycle to hang
  `OnDisable` on — neither of which the runtime sweep can detect either, since neither is a
  `UnityEngine.Object`. A scope only records subscriptions it actually made, so handing it an
  already-subscribed listener does not transfer ownership; subscribing into a disposed scope throws
  `ObjectDisposedException` rather than silently attaching something nothing will ever detach.
  Allocation is one delegate per subscription, at setup time — the dispatch path is untouched.

### Fixed
- **`AddModifier`/`RemoveModifier` threw when called during a flush, and the throw was then
  swallowed.** `Instantiate` inside a listener runs `Awake`/`OnEnable` in that same call stack, so a
  spawned object that registers a modifier was registering mid-flush without ever intending to. The
  `InvalidOperationException` that followed was caught by the containment `try/catch` in
  `RunListeners`, logged as *"Listener X threw while handling Y"* — naming the spawner, not the
  modifier — and the modifier silently never registered. Contained, but broken, and pointing at the
  wrong line.

  Both now defer through the same mechanism `Subscribe`/`Unsubscribe` already used, with the same
  asymmetry and for the same reasons: an **add** takes effect at `EndDispatch`, so every event in one
  flush sees an identical modifier chain — a pipeline that changed between event 1 and event 5 of the
  same flush is exactly the nondeterminism this package exists to remove. A **remove** takes effect
  immediately (the slot is nulled and `RunModifiers` skips it, then the list is compacted at
  `EndDispatch`), because detaching is a safety operation that cannot wait. Remove-then-add inside
  one flush revives the original slot rather than re-inserting, so it does not disturb registration
  order among equal-`Order` modifiers. `ModifierCount` now accounts for both pending sets.

### Known limitations
- **None of this has run under Unity.** The generator and analyzer changes are covered — Spike 5
  passes, including two new cases pinning that SEB021 does not misread the scoped overload, and the
  golden snapshot was reviewed. But `Runtime/` was never compiled by Unity and the runtime tests
  (12 new in `LeakSweepTests`, 4 new in `ModifierJobTests`) have never executed. beta.4 is the
  precedent for why that matters: the suite had only ever been reasoned about, and running it for
  real produced 8 failures. Treat this entry as unverified until the suite runs green.
- **Events already queued when a scene unloads are still dispatched with a stale payload.** The
  destroyed-*listener* half of that problem is closed by the sweep above, since `sceneUnloaded` fires
  before any subsequent flush. The payload half is not: an event holding a `Transform` from the
  unloaded scene is delivered to surviving listeners as if nothing happened. Clearing the queue on
  unload would silently swallow events belonging to persistent scenes, and flushing it would run
  listeners at a point outside the phase contract — both worse than the disease, so neither was done.
  Listeners must null-check reference fields they carry. If this ever costs real debugging time, the
  shape of the fix is a dev-build-only check: the generator knows which `[Event]` structs hold
  references, so it can flag a field that was **alive at publish and dead at dispatch** — precise
  about the in-flight case, silent on the legitimate "already dead when published" one, and compiled
  out of release entirely.

### Diagnostics
- SEB021 stays silent on the scoped overload rather than misreading it as an unbalanced subscribe.
  Two harness cases pin this: a `MonoBehaviour` that scopes its own subscription, and a spawner that
  scopes one on another object's behalf.

## [2.0.0-beta.4] — 2026-08-03

No breaking changes.

### Fixed
- **The first 8 test failures the suite has ever produced under a real Unity project.** The package's
  own tests had only ever been reasoned about, never executed by the Unity Test Framework; both
  causes were invisible outside it.
  - `ExceptionContainmentTests` (5) matched `LogAssert` against `"threw while handling"`, which lives
    in the *stack trace*, not the message line. Unity renders a wrapped exception inner-first, so the
    message line was the payload's. Containment itself was correct the whole time.
  - `DriverTests.RegisterPipeline_ConflictingTick` registered a synthetic `FakeAssemblyA` manifest to
    provoke a conflict, and registration is permanent for the domain. That manifest names a type that
    does not exist, so every `AssertNoListeners()` running after it threw *Cannot resolve event type*
    — behaving exactly as designed (it refuses to report a pass it could not verify) while the victim
    was an unrelated fixture. New internal `EventBusDriver.UnregisterPipeline(assemblyName)` releases
    a manifest and the phase→tick claims that assembly owns — visible to the test assembly only, not
    part of the public surface.
- **A contained exception now says what broke on its first line, in every build configuration.** The
  culprit's name and the event's name were passed as a wrapper *message* around the original
  exception; Unity puts that at the bottom of the stack trace as `Rethrow as Exception:`, so the
  console showed only `InvalidOperationException: <payload message>` and the reader had to scroll to
  learn which listener, on which event. Worse, the whole wrapper was inside
  `#if UNITY_EDITOR || DEVELOPMENT_BUILD`: release builds got no names at all — the one configuration
  with no debugger attached. Both fixed; there is now a single reporting path for all configurations.
  beta.3 unified the *control flow* of containment, this unifies its *diagnostics*.

### Added
- **SEB021** — a `MonoBehaviour` that subscribes to the bus but never unsubscribes. Destroying the
  GameObject does not detach it, and the bus then calls `OnEvent` on a destroyed object, throwing
  `MissingReferenceException` on every subsequent event. The runtime already catches this and
  detaches the listener, but that check costs a native null-comparison per listener per event and so
  is compiled into editor and development builds only — leaving the bug invisible precisely where it
  bites. Rather than pay that cost on every dispatch at swarm scale, the mistake is now unbuildable.
  Add `[AutoSubscribe]` or unsubscribe in `OnDisable()`. Scoped to `MonoBehaviour`: only a Unity
  object can be destroyed out from under a live reference.

### Fixed (continued)
- **SEB021 reported correct code when the detach helper lived on a base class.** `OnDisable() =>
  base.Detach()` reads, from the derived type alone, as a class that subscribes and never
  unsubscribes — the analyzer only sees that type's own bodies. It now stays silent whenever a base
  class written in the same compilation mentions unsubscribing at all. Coarse on purpose: the check
  can only ever silence the diagnostic, never raise it, because one warning on correct code is how a
  whole analyzer gets switched off and the other twelve go with it.
- **`link.xml`** pinning `ListenerOrderAttribute` and `EventModifierAttribute`. Both orders are read
  by runtime reflection on user types; IL2CPP managed stripping could remove the attribute usages,
  and the reflection call would then return nothing and fall back to order 0 — listeners and
  modifiers silently running in registration order instead of the declared one, with no exception and
  no log, in release builds only.

### Testing
- SEB021 gained six harness cases (`Spikes~/Spike5_AnalyzerHarness`), positive and negative,
  including the base-class case above — which is how that false positive was found rather than
  shipped. Every SEB diagnostic now has coverage there.

### Known limitations
- **No benchmarks.** "Deterministic, allocation-free on the dispatch path" is currently a claim from
  reading the code, not a measurement. Nothing in the repo measures dispatch cost, queue growth or
  allocation.
- **`Unsubscribe` is O(n) in the listener count** (`List.IndexOf` plus a second scan on the pending
  list during dispatch), so detaching n listeners is O(n²). Untested at scale and unlikely to matter
  for the tens-of-listeners case, but it is a cold path nobody has profiled.
- **IL2CPP: builds, but the ordering is not yet proven under stripping.** A release build now
  compiles and links, which rules out the AOT failures a static-generic bus can hit — no missing
  generic instantiations, no linker rejection of `link.xml`. It does not rule out the failure
  `link.xml` exists for: stripped `[ListenerOrder]` / `[EventModifier]` usages make the reflection
  read return nothing and the order fall back to 0. That produces no build error and no runtime
  error — only listeners running in registration order. Proving it takes a built player that asserts
  two ordered listeners fire in the declared order.

## [2.0.0-beta.3] — 2026-08-02

No breaking changes. Nothing new is required of a project that only wants publish/subscribe.

### Fixed
- **Listener and modifier exceptions are now contained in every build configuration.** The
  `try/catch` used to be wrapped in `#if UNITY_EDITOR || DEVELOPMENT_BUILD`, so in a release build
  an exception escaped `RunListeners`, then the dequeue loop in `Flush`, then the generated
  phase-flush method, then `EventBusDriver.RunSite` — one throwing listener silently dropped the
  rest of that event's queue **and every later phase of that tick site for the frame**. In the
  editor the same code was a red log line and nothing else. Control flow is now identical
  everywhere; only the message detail is still trimmed outside dev builds.

### Added
- `[ListenerOrder(n)]` — defines the order between listeners of the *same* event. Optional: with
  no attribute, order stays registration order exactly as before, and the sorted path is never
  entered until some listener actually carries the attribute. Same shape and rules as
  `[EventModifier(n)]`: lower runs first, no attribute counts as 0, equal values keep registration
  order. Closes the gap where the only way to order two listeners was to invent an extra event
  type just to split a phase.
- SEB019 — publishing after the event's own flush point in the frame. Where SEB008 compares two
  phase numbers (and only fires inside a listener), SEB019 compares where the *publishing code*
  runs in the frame against where the event flushes, which covers the common case of a publisher
  that is not a listener at all. Recognises `MonoBehaviour.FixedUpdate/Update/LateUpdate` and
  VContainer's `IFixedTickable`/`ITickable`/`ILateTickable`; stays silent everywhere else,
  including lambdas and local functions inside those methods.
- SEB020 — `[ListenerOrder]` on a class that implements no listener interface.
- Startup log of the resolved frame order (editor and development builds): what actually got
  injected into each PlayerLoop site and in what order, plus every registered phase with its tick
  and events. Sanne, VContainer and UniTask anchor to the same PlayerLoop points, and the
  resulting order was previously invisible.

### Changed
- Documentation pass. `README.md` now keeps only the minimum API above its "You can stop here."
  line — `[AutoSubscribe]` and the testing sections had drifted above it — and everything below
  is reachable from one table. `MIGRATION.md` gained a beta.2 → beta.3 section and no longer
  claims the framework refuses to promise a listener order, which `[ListenerOrder]` changed.
- `V2_IMPLEMENTATION_PLAN.md` removed: it was the internal build plan for this rewrite, complete
  and now shipping inside the package for no reason. Its history is in git.

## [2.0.0-beta.2] — 2026-08-02

No breaking changes from beta.1.

### Added
- `Sanne.EventBus.TestSupport` assembly (`UNITY_INCLUDE_TESTS` only) with `SanneTest`:
  `EnsureBootstrapped()`, `ResetAll()`, `FlushFrame()`, `FlushPhase(phase)`, `DisposeAll()`.
  It drives the real `EventBusDriver` — the same flush delegates, tick order and cascade loop
  production uses — so a test harness can no longer drift from shipping semantics. Makes phase
  ordering assertable from EditMode tests, where `[RuntimeInitializeOnLoadMethod]` never runs.
- `[AutoSubscribe]` on a `partial` listener class: the generator emits `SubscribeEvents()` /
  `UnsubscribeEvents()` covering every `IEventListener<T>` the class implements. A MonoBehaviour
  that declares neither `OnEnable` nor `OnDisable` also gets those two methods generated; every
  other shape (plain services, DI lifecycles, a MonoBehaviour with its own `OnEnable`) calls the
  pair from whatever lifecycle it has.
- Main-thread guard on `Publish`, `Subscribe`, `Unsubscribe`, `AddModifier`, `RemoveModifier`
  and `Flush`. Off-thread calls are logged and rejected in editor and development builds instead
  of corrupting `Queue<T>` / `List<T>` silently. Zero cost in player builds.
- SEB015 — two events competing for one `Events.<Name>`; the loser used to be dropped silently.
- SEB016 — `[AutoSubscribe]` on a class that is not `partial`, or implements no listener interface.
- SEB017 — `SubscribeEvents()` never called anywhere in the class.
- SEB018 — `SubscribeEvents()` with no matching `UnsubscribeEvents()`.

- `SanneTest.AssertNoListeners()` — fails with the offending event type names when anything is
  still subscribed. The existing destroyed-MonoBehaviour safety net cannot see plain services;
  this covers them, and it fails at the moment the code is written rather than as a slow leak.
- `EventPipelineEntry.MetadataTypeName` — the reflection-ready form of the event type name
  (`Ns.Outer+Inner`), alongside the display form `EventTypeName` (`Ns.Outer.Inner`). Without it,
  `Type.GetType` silently returned null for any event struct nested inside another type, so both
  `AssertNoListeners()` and the editor window's live stats skipped those events. For the assert
  that meant reporting a pass it never verified; it now refuses to pass on an unresolvable type.
  The constructor takes one more argument — it is called by generated code, so a recompile is
  all it takes.

### Changed
- **All diagnostic and runtime messages are now in English** — the SEB descriptors, every
  `Debug.Log*` and exception in `EventBus`, `EventBusDriver` and `JobIngress`, the generated
  non-convergence error, and both `[Obsolete]` notes. Wording, and the cause → consequence → fix
  shape of each message, is unchanged.
- The analyzer harness now runs analyzers against the post-generator compilation, so generated
  code must compile as part of the test suite. Snapshot golden covers `[AutoSubscribe]` output.

## [2.0.0-beta.1] — 2026-08-01

Full rewrite of the dispatch core. Breaking — see [MIGRATION.md](MIGRATION.md).

### Added
- `Events.<Name>` generated facade — the only intended call surface.
- `[Event]` with optional phase; `[EventPhaseSet]` enums with `[Tick(TickSite)]`.
- `IEventModifier<T>` + `[EventModifier(order)]` — ordered event transformation before listeners.
- PlayerLoop driver (no scene object): EarlyUpdate/FixedUpdate/Update/LateUpdate tick sites,
  global phase order across assemblies, same-phase cascade loop completing in one frame.
- `JobIngress<T>` producer contract: `AsParallelWriter()` + `AddProducer(handle)` /
  `ScheduleProducer(job, ...)`; drained into the single bus.
- Roslyn analyzer + generator in one DLL: SEB001/005/008/010/011/012/013/901,
  pipeline manifest with source locations.
- Editor window *Window ▸ Sanne ▸ Event Bus*: live pipeline per tick site, phase, evt/flush,
  queued, modifiers, listeners, owning assembly; click-through to source; runaway and
  non-convergence alerts.
- Robustness: exception containment per listener, destroyed-listener auto-removal,
  immediate mid-flush unsubscribe, nested-flush rejection, queue trim after bursts (P1),
  runaway-queue detection in dev builds (P2).
- Test suite ships in the package (`Tests/Runtime`, 38 tests) plus a Roslyn harness with
  golden-file snapshot of generated code.

### Changed
- `OnEvent(ref T)` → `OnEvent(in T)`; mutation moved to modifiers.
- Publishing from user `LateUpdate` is now processed the same frame.
- Unsubscribe during flush takes effect immediately.
- `Native` events flow through the same `EventBus<T>` after drain.

### Removed
- `EventBusDriver` MonoBehaviour and its scene GameObject.
- `BatchedEventBus<T>` (subscribe path) and raw `GetParallelWriter()`.
- `[EventFlushOrder]` (replaced by `[Event]`).

## [1.0.0] — 2026-07-31

Initial release.
