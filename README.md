# Sanne Event Bus

> Snapshot of version 2.0.0-beta.5. This repository is not updated.

An enemy dies. `ScoreSystem` publishes `ScoreChangedEvent`. The HUD updates.
**Three systems, one frame, no stutter — and none of them reference each other.**

```csharp
[Event]
public struct ScoreChangedEvent { public int NewScore; }

public class ScoreSystem : MonoBehaviour, IEventListener<EnemyDiedEvent>
{
    public void OnEvent(in EnemyDiedEvent e)
        => Events.ScoreChanged.Publish(new ScoreChangedEvent { NewScore = _score += e.Points });
}

public class HUD : MonoBehaviour, IEventListener<ScoreChangedEvent>
{
    void OnEnable()  => Events.ScoreChanged.Subscribe(this);
    void OnDisable() => Events.ScoreChanged.Unsubscribe(this);
    public void OnEvent(in ScoreChangedEvent e) => _label.text = e.NewScore.ToString();
}
```

That is the whole API for most projects: `[Event]` on a struct, `Events.<Name>.Publish`,
`Subscribe`/`Unsubscribe` in `OnEnable`/`OnDisable`, and `OnEvent(in T)`.
The `Events` facade is generated for you the moment the struct compiles — no registration,
no scene object, no configuration.

## Installation

**Window → Package Manager** → **+** → **Add package from git URL...**, then paste:

```
https://github.com/tsan2711/sanne-eventbus.git
```

Requires Unity 6000.0+ and `com.unity.collections` 2.5.1+.

## When do listeners run?

Events are queued, not dispatched on the spot. Queues are flushed at fixed points in the
frame (driven from the PlayerLoop — there is no driver GameObject):

- Publish **before** your event's flush point in the frame → delivered **the same frame**.
- Publish **after** it → delivered **next frame**, and the analyzer warns you at compile time
  (SEB008 from a listener of a later phase, SEB019 from `LateUpdate` and friends).
- Chains within the same phase — A's listener publishes B, B's listener publishes C —
  always complete **in the same frame**.

Writing the event struct itself has exactly one rule worth reading: [docs/events.md](docs/events.md).

## Performance, honestly

Zero allocation per frame after warmup — like every decent static-generic bus.
Dispatch cost is comparable to the alternatives. What you gain over them is
**deterministic order** (phases, listener order, modifier chains) and
**compile-time diagnostics** ([docs/diagnostics.md](docs/diagnostics.md)) instead of silent frame delays.

## You can stop here.

Everything above is the whole framework for a project that just wants publish/subscribe.
Each section below is optional and independent — read one when you hit the problem it solves.

| If you want to | Read |
|---|---|
| Stop writing `Subscribe`/`Unsubscribe` by hand | [Skipping the boilerplate](#skipping-the-subscribe-boilerplate) |
| Subscribe objects whose lifetime you do not own | [Subscriptions you did not make yourself](#subscriptions-you-did-not-make-yourself) |
| Flush events in tests, where the PlayerLoop never runs | [Testing](#testing) |
| Enforce ordering **between event types** | [docs/phases.md](docs/phases.md) |
| Order two listeners of the **same** event | [docs/phases.md](docs/phases.md#ordering-guarantees) |
| Transform an event before listeners see it | [docs/modifiers.md](docs/modifiers.md) |
| Run a phase at FixedUpdate or Update | [docs/phases.md](docs/phases.md#tick) |
| Publish from inside a Burst job | [docs/jobs.md](docs/jobs.md) |
| Understand a SEB error the compiler gave you | [docs/diagnostics.md](docs/diagnostics.md) |

## Skipping the subscribe boilerplate

Mark the class `[AutoSubscribe] partial` and the generator writes the wiring for every
`IEventListener<T>` it implements:

```csharp
[AutoSubscribe]
public partial class HUD : MonoBehaviour, IEventListener<ScoreChangedEvent>
{
    public void OnEvent(in ScoreChangedEvent e) => _label.text = e.NewScore.ToString();
}
```

For a MonoBehaviour that declares neither `OnEnable` nor `OnDisable`, that is all of it — the
generator supplies both. Add your own `OnEnable` later and the generator simply stops writing
them, handing you back a `SubscribeEvents()` / `UnsubscribeEvents()` pair to call yourself; it
never dead-ends.

Everything else — plain services, DI-managed objects, a MonoBehaviour with its own `OnEnable` —
gets that same pair, to call from whatever lifecycle it actually has:

```csharp
[AutoSubscribe]
public partial class LootService : IStartable, IDisposable, IEventListener<ChestOpenedEvent>
{
    public void Start()   => SubscribeEvents();
    public void Dispose() => UnsubscribeEvents();
    public void OnEvent(in ChestOpenedEvent e) { ... }
}
```

The analyzer does not care which lifecycle you use, only that the two halves balance: never
subscribing is SEB017, subscribing without unsubscribing is SEB018.

## Subscriptions you did not make yourself

`[AutoSubscribe]` and SEB017/018/021 all work on one assumption: the object that subscribes is the
object that unsubscribes, in the same class. A spawner that subscribes the enemies it creates
breaks that assumption, and the analyzer deliberately stays quiet there rather than guess at a
lifetime it cannot see. The leak that follows is the worst-behaved kind — one more listener per
load/unload cycle, silent until the frame budget goes.

Hand those subscriptions an `EventScope` and dispose it where the owner dies:

```csharp
public class Wave : MonoBehaviour
{
    readonly EventScope _scope = new EventScope();

    void Spawn(Enemy e) => Events.Damage.Subscribe(e, _scope);

    void OnDestroy() => _scope.Dispose();
}
```

One scope spans any number of event types and takes modifiers too
(`Events.Damage.AddModifier(m, _scope)`). Disposing detaches everything it attached, in reverse
order, exactly once. It only records subscriptions it actually made, so passing it a listener that
was already subscribed does not quietly transfer ownership of that subscription.

This is also the answer for a plain C# service that has no Unity lifecycle to hang `OnDisable` on
and is not a `UnityEngine.Object` — nothing at runtime can tell that such an object is dead, so an
explicit scope is the only thing that can detach it.

A pool wants a scope for the same reason, not a sweep: it already knows the exact moment an object
comes back, which is a better lifetime signal than anything that has to go looking. Give each
pooled object a scope, dispose it on release.

For destroyed `UnityEngine.Object`s the bus does have a runtime net underneath all of this: it
sweeps every bus when a scene unloads — the one moment a whole batch of objects is known to have
died — detaches them, and logs one error naming each leaking type. `EventBusDriver.Sweep()` runs
the same pass on demand. The sweep costs one pass per bus per unload; unlike a per-event check it
is not in the dispatch path, so it runs in release builds too. There is no periodic sweep and there
will not be one: every trigger the bus has is a deterministic point you can name.

In the editor and in development builds you rarely reach the sweep at all — a destroyed listener is
reported and detached at the first dispatch after it dies. The sweep is what carries that into a
release build, where that per-event check is compiled out.

## Testing

Flushes are driven from the PlayerLoop, which never runs in EditMode tests — so a publish there
would sit in the queue forever. `Sanne.EventBus.TestSupport` drives the real driver instead of
simulating it:

```csharp
using Sanne.EventBus.TestSupport;

[SetUp]    public void SetUp()    => SanneTest.ResetAll();
[TearDown] public void TearDown() => SanneTest.ResetAll();

[Test]
public void CombatResolvesBeforeScoring()
{
    Events.EnemyDied.Publish(new EnemyDiedEvent { Points = 10 });
    SanneTest.FlushFrame();
    Assert.AreEqual(10, _score.Value);
}
```

`FlushFrame()` runs exactly what one frame runs — every tick site, in phase order, cascades and
`Native` drains included. `FlushPhase(phase)` runs a single phase, which is how you assert that
one phase really does land before another. `ResetAll()` clears every queue and listener list so
static bus state cannot leak between tests. The assembly is constrained to `UNITY_INCLUDE_TESTS`,
so it never reaches a player build.

### Catching leaked listeners

The bus holds a strong reference to every listener, so a subscribe with no matching unsubscribe
keeps its owner alive forever. A destroyed MonoBehaviour is caught by the scene-unload sweep, but
a plain service has no such tell — nothing at runtime can see that it is dead.
`AssertNoListeners()` turns that into a test failure naming the event types still subscribed:

```csharp
[TearDown]
public void TearDown()
{
    SanneTest.AssertNoListeners();
    SanneTest.ResetAll();
}
```

Put it in a test that exercises the real lifetime of your services — build the container, run,
dispose it — and it catches a missing `UnsubscribeEvents()` at the moment you write it rather
than as a slow leak in a build.

## Threading

The bus is main-thread only. `Publish`, `Subscribe`, `Unsubscribe`, `AddModifier`,
`RemoveModifier` and `Flush` reject off-thread calls with an error in the editor and development
builds rather than corrupting the queue in silence. Publishing from a job is a separate,
supported path: `EventStorage.Native` + `AsParallelWriter()` → [docs/jobs.md](docs/jobs.md).

## Samples

Four samples, in increasing order of what they ask of you — install from the Package Manager
window: **Basic** (the API above and nothing else), **Phase Cascade** (a bullet game whose whole
reaction chain lands in one frame), **Damage Pipeline** (modifier chains), **Job Producer**
(publishing from `IJobParallelFor`).

## License

MIT — [LICENSE.md](LICENSE.md)
Made on a whim by Sang, 31/7/2026. Take it if you need it hahaa
