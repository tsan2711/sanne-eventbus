# Phases

Without a phase, every event flushes at `EventPhase.Default` (500) in LateUpdate.
That is correct for most events. Reach for phases when one event type must be
processed **before** another within the same frame.

## Declaring phases

Any `int` works directly:

```csharp
[Event(10)]  public struct CollisionEvent   { public int A, B; }
[Event(20)]  public struct DamageEvent      { public int Amount; }
```

Lower value flushes first. For readable names, declare a phase set once:

```csharp
[EventPhaseSet]
public enum GamePhases
{
    Physics = 10,
    Combat  = 20,
    Score   = 30,
}

[Event(GamePhases.Combat)]
public struct DamageEvent { public int Amount; }
```

The enum must live in an assembly that **every assembly declaring events can reference** —
usually your core/shared assembly.

## <a name="tick"></a>Tick sites

By default phases run in LateUpdate. A phase can run at a different point of the frame:

```csharp
[EventPhaseSet]
public enum GamePhases
{
    [Tick(TickSite.FixedUpdate)] Physics = 10,
    [Tick(TickSite.Update)]      Combat  = 20,
    Score = 30,
}
```

Sites run in this order within a frame: `EarlyUpdate` → `FixedUpdate` → `Update` → `LateUpdate`.
Phase values must be monotonic with that order — the generator errors (SEB010) if a later
enum value runs at an earlier site, because it would silently mean "next frame".

Three semantic consequences of the tick model:

1. A `FixedUpdate` phase flushes **0..N times per frame** — physics can tick zero or several
   times in one render frame. It also stops entirely at `timeScale = 0`; if you keep publishing
   into a Fixed phase while paused, the queue grows (a dev-build error tells you at 10k pending).
2. Publishing **backwards across ticks** — e.g. from `LateUpdate()` into a phase that flushes at
   `Update` — delays delivery one frame, same rule as backward phases. The analyzer flags this
   when it can see where in the frame the publishing code runs
   ([SEB019](diagnostics.md#seb019)).
3. A `ParallelWriter` obtained this frame must not be cached across frames ([jobs.md](jobs.md)).

## Ordering guarantees

- Between phases: strictly by phase value, across **all** assemblies.
- Within one phase, between assemblies: assembly load order — **do not depend on it**.
  If you need order inside a phase, that's a job for two phases or a modifier chain.
- Same-phase cascades (listener publishes another event of the same phase) complete in the
  same frame, regardless of type names. Cycles are cut and reported after 8 rounds.
- Publishing into a **lower** phase than the one currently flushing is delivered next frame;
  the analyzer flags it at compile time (SEB008). Equal phase is fine — same frame.
- Listener order within one event type follows registration order, which in practice means
  hierarchy, pooling and spawn order — fine until it isn't. When two listeners of the *same*
  event need a defined order, put `[ListenerOrder(n)]` on the listener class: lower runs first,
  no attribute counts as `0`, and equal values keep registration order. Same shape and same rules
  as `[EventModifier(n)]`, and it costs nothing while nobody uses it.

  ```csharp
  [ListenerOrder(-10)]
  public class InventoryModel : IEventListener<InventoryChangedEvent> { ... }

  public class InventoryPanel : IEventListener<InventoryChangedEvent> { ... }
  ```

  Use a modifier instead when you want to *change* the event rather than order the reactions to it.

## Proving the order in a test

Phase ordering is the guarantee this package exists for, so it should be under test in your
project too, not just in ours. `Sanne.EventBus.TestSupport` drives the real driver:

```csharp
using Sanne.EventBus.TestSupport;

Events.Damage.Publish(new DamageEvent { Amount = 10 });
SanneTest.FlushPhase(GamePhases.Combat);
Assert.AreEqual(90, health.Value);
Assert.AreEqual(0, score.Value, "scoring ran inside the combat phase");

SanneTest.FlushPhase(GamePhases.Scoring);
Assert.AreEqual(10, score.Value);
```

`SanneTest.FlushFrame()` runs every tick site in order — a whole frame, cascades included.
Note that `FlushPhase` runs one phase in isolation, which is exactly what you want for an
ordering assertion but is *not* what a real frame does; use `FlushFrame` for behavior tests.
