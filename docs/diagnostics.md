# Diagnostics reference

Every SEB diagnostic links here. Severity **Error** blocks compilation on purpose — each one
is a bug that would otherwise surface as a silent frame delay or a leak at runtime.

<a id="seb001"></a>
## SEB001 — struct used as event without `[Event]` (Error)

A type implements `IEventListener<T>`/`IEventModifier<T>` for a struct that has no `[Event]`
attribute. The generator never wires such a struct, so it would **never be flushed**:
subscribing works, publishing works, nothing ever arrives.

**Fix:** add `[Event]` to the struct.

<a id="seb005"></a>
## SEB005 — `Native` event contains a reference-type field (Error)

`EventStorage.Native` events live in a `NativeQueue<T>` and must be unmanaged.

**Fix:** replace the reference field with an ID or index, or drop `Native`.

<a id="seb008"></a>
## SEB008 — backward-phase publish (Warning)

A listener of phase X publishes an event of phase Y where **Y < X**. Y's flush point already
ran this frame, so the event is delivered **next frame**. Nothing is lost — but if you expected
same-frame delivery, this is the silent one-frame delay bug, caught at compile time.

Equal phase is *not* flagged: same-phase cascades complete in the same frame.

**Fix:** raise Y's phase above X, or accept the one-frame delay and suppress locally.

<a id="seb010"></a>
## SEB010 — phase set violates phase→tick monotonicity (Error)

Within a frame, tick sites run `EarlyUpdate → FixedUpdate → Update → LateUpdate`.
If a higher phase value is assigned to an *earlier* tick site (or two `[EventPhaseSet]` enums
give the same phase value different ticks), "later phase" would silently mean "next frame".

**Fix:** keep phase values increasing in tick-site order, and give each phase value one tick.

<a id="seb011"></a>
## SEB011 — event struct larger than 64 bytes (Info)

Events are copied twice (enqueue + dequeue). Large structs multiply that memcpy by the event
rate. Consider carrying an ID and looking the data up on the receiving side.

<a id="seb012"></a>
## SEB012 — modifier publishes an event (Error)

`Modify(ref T)` must be a pure transform of the event in hand. Publishing from inside a
modifier hides game logic in the transformation chain and breaks the "modifiers then
listeners" reasoning model.

**Fix:** move the publish into a listener of the same event.

<a id="seb013"></a>
## SEB013 — listener tries to mutate the event (Info)

Listeners receive `in T` — read-only, and the assignment below this Info is already a compiler
error (CS8332). If you want to change the event before other listeners see it, that is a
modifier: `IEventModifier<T>`, `Modify(ref T)`, `AddModifier`. See [modifiers.md](modifiers.md).

<a id="seb015"></a>
## SEB015 — two events compete for one facade name (Error)

The facade drops a trailing `Event` from the struct name, so `CoinEvent` becomes `Events.Coin`.
When two events in the same namespace end up wanting the same facade name and the struct names
themselves also collide — typically two nested `Inner` structs under different outer types — only
one of them can own `Events.<Name>`. Before this diagnostic existed the loser was dropped in
silence and had no supported call surface at all.

**Fix:** rename one of the structs, or move them into separate namespaces.

<a id="seb016"></a>
## SEB016 — `[AutoSubscribe]` cannot generate (Warning / Error)

Two shapes:

- The class implements no `IEventListener<T>`, so there is nothing to subscribe (Warning).
- The class — or an outer class containing it — is not `partial`, so the generator cannot add
  `SubscribeEvents()` / `UnsubscribeEvents()` to it (Error).

**Fix:** add a listener interface, or add the `partial` keyword.

<a id="seb017"></a>
## SEB017 — `SubscribeEvents()` is never called (Warning)

`[AutoSubscribe]` generated the pair, but nothing in the class ever calls the subscribe half, so
the listener never receives anything — no log, no exception. The check is lifecycle-agnostic: it
does not care *where* you call it, only that you do. `OnEnable()`, `IStartable.Start()`, a
constructor and an `Initialize()` all count equally.

MonoBehaviours that declare neither `OnEnable` nor `OnDisable` are exempt: the generator writes
those two methods itself, so the call already exists.

**Fix:** call `SubscribeEvents()` wherever the object starts living.

<a id="seb018"></a>
## SEB018 — `SubscribeEvents()` without `UnsubscribeEvents()` (Warning)

The bus holds a strong reference to every listener. A subscribe with no matching unsubscribe keeps
the object alive forever and keeps delivering events to it long after you consider it dead. This
is the POCO counterpart of the destroyed-MonoBehaviour safety net, which cannot see plain services.

**Fix:** call `UnsubscribeEvents()` from the opposite end of the lifecycle — `OnDisable()`,
`Dispose()`, `Deinitialize()`.

SEB018 is a compile-time guess: it only sees whether the two halves exist. To check what actually
happened at runtime, call `SanneTest.AssertNoListeners()` in a test tear-down — it names every
event type left subscribed.

<a id="seb019"></a>
## SEB019 — publishing after the event's flush point in the frame (Warning)

SEB008 compares two phase numbers. SEB019 compares *where the publishing code runs in the frame*
against where the event flushes — which catches the far more common case, because most publishers
are not listeners at all:

```csharp
[EventPhaseSet]
public enum MyPhases { [Tick(TickSite.Update)] Combat = 100 }

public class Weapon : MonoBehaviour
{
    void LateUpdate() => Events.Shot.Publish(new ShotEvent());
}
```

`LateUpdate` runs after the `Update` flush, so `ShotEvent` is delivered a frame late — every
frame, forever. Nothing fails; the game just feels off.

The analyzer only recognises places where the frame position is unambiguous:

| Where the publish sits | Position |
|---|---|
| `MonoBehaviour.FixedUpdate/Update/LateUpdate()` | that tick site |
| VContainer `IFixedTickable.FixedTick()` / `ITickable.Tick()` / `ILateTickable.LateTick()` | that tick site |
| anywhere else — helper methods, lambdas, local functions, async, input callbacks | unknown → **silent** |

It never guesses. A missed case is acceptable; a warning that cries wolf would get the whole
analyzer switched off. DOTS `ISystem.OnUpdate` is deliberately not recognised: mapping a system
group to a tick site depends on the bootstrap, and a wrong answer here is worse than no answer.

**Fix:** either give the phase a later tick in its `[EventPhaseSet]`, or publish from a method
that runs before the flush. If the one-frame delay is intended, suppress SEB019 at that call.

<a id="seb020"></a>
## SEB020 — `[ListenerOrder]` on a class that is not a listener (Warning)

The attribute only affects classes implementing `IEventListener<T>`. On anything else it silently
does nothing.

**Fix:** add the listener interface, or drop the attribute. Ordering a *modifier* is
`[EventModifier(n)]`.

<a id="seb021"></a>
## SEB021 — MonoBehaviour listener that never unsubscribes (Warning)

The class subscribes to the bus but nothing in it ever unsubscribes. Destroying the GameObject does
not detach it: the bus holds a strong reference and keeps calling `OnEvent` on a destroyed object,
which throws `MissingReferenceException` on every event from then on.

In the editor and development builds the bus notices the destroyed object, logs, and detaches it for
you. That check costs a native null-comparison per listener per event, so it is **not** compiled into
release builds — which means the bug is invisible in exactly the configuration where it bites. This
diagnostic moves the failure to compile time so the runtime does not have to pay for it.

**Fix:** add `[AutoSubscribe]` and let the generator write the `OnEnable`/`OnDisable` pair, or
unsubscribe in `OnDisable()` yourself.

Scoped to `MonoBehaviour` deliberately. A plain service that leaks a subscription wastes memory and
keeps receiving events; a destroyed Unity object additionally *throws* every time, and only Unity
objects can be destroyed out from under a live reference.

<a id="seb901"></a>
## SEB901 — `Native` event but no `Unity.Collections` reference (Error)

The declaring assembly cannot host the `NativeQueue<T>` ingress without the reference.

**Fix:** add `Unity.Collections` to the asmdef references, or drop `Native`.

## Runtime diagnostics

These behave identically in every build configuration:

- **Listener or modifier exception** — logged and contained. The listeners after it still run, the
  rest of the queue is still delivered, and the later phases of the frame still flush. The report
  names the culprit and the event on its FIRST line — `[Sanne] Listener HeatService threw while
  handling OverheatEvent — InvalidOperationException: ...` — with the original exception's type,
  message and stack folded in after it. Identical in every build configuration, control flow and
  message both: a shipped build is where no debugger is attached, so it is the last place worth
  trimming the only line that identifies what broke.
- **Nested flush** — a listener called `Flush()` on the bus currently dispatching; thrown.

### Editor and development builds only

- **Destroyed listener auto-removed** — a `UnityEngine.Object` listener was destroyed without
  `Unsubscribe`; the bus logs an error, removes it, and keeps running. This is the one safety net
  that is genuinely absent from release builds, because the check costs a native null-comparison per
  listener per event — [SEB021](#seb021) catches the same mistake at compile time instead. Fix the
  `OnDisable`.
- **Resolved frame order** — one log line at startup showing what actually got injected into each
  PlayerLoop site, in the order the engine resolved it, plus every registered phase and its tick.
  Sanne, VContainer and UniTask all anchor to the same points, and which one lands first decides
  whether a publish makes it into the current frame — this makes that visible instead of leaving
  it to be discovered as a one-frame delay.
- **Phase did not converge after 8 rounds** — a same-phase publish cycle (A → B → A). The cycle
  is cut for this frame and an error names the phase. Open *Window ▸ Sanne ▸ Event Bus*.
- **Queue runaway (10k pending)** — one error per event type when a write queue passes 10,000
  events without a flush. Usual causes: publishing every frame into a backward phase, a phase
  whose tick never runs, or `timeScale = 0` stopping a FixedUpdate phase while publishers keep going.
- **Called from a worker thread** — `Publish`, `Subscribe`, `Unsubscribe`, `AddModifier`,
  `RemoveModifier` and `Flush` are main-thread only: the queue and listener list are plain
  `Queue<T>` / `List<T>`. An off-thread call is rejected and logged instead of silently corrupting
  state. To publish from a job, declare the event `EventStorage.Native` and use
  `Events.<Name>.AsParallelWriter()` / `ScheduleProducer()` — see [jobs.md](jobs.md).
