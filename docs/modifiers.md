# Modifiers

A modifier transforms an event **before any listener sees it**. Listeners read (`in T`);
modifiers write (`ref T`). This is the one sanctioned way to mutate an event.

```csharp
[Event] public struct DamageEvent { public int Amount; }

[EventModifier(0)]
public class ShieldModifier : IEventModifier<DamageEvent>
{
    public void Modify(ref DamageEvent e) => e.Amount -= 5;
}

[EventModifier(10)]
public class ArmorModifier : IEventModifier<DamageEvent>
{
    public void Modify(ref DamageEvent e) => e.Amount /= 2;
}
```

```csharp
Events.Damage.AddModifier(_shield);
Events.Damage.RemoveModifier(_shield);
```

Rules:

- Order runs low → high (`[EventModifier(0)]` before `[EventModifier(10)]`);
  equal order keeps registration order.
- Modifiers run once per event, before the listener loop. No modifiers → zero overhead.
- A modifier must be a pure transform of the event in hand. Publishing another event from
  inside `Modify()` is a compile error (SEB012) — publish from a listener instead.
- `AddModifier`/`RemoveModifier` during a flush are deferred exactly the way `Subscribe` is: an
  add takes effect after the flush ends, so every event in one flush goes through the same chain.
  A remove takes effect immediately, so a modifier can be detached the moment its owner dies.
  This matters because `Instantiate` inside a listener runs `Awake`/`OnEnable` right there in the
  same call stack — if that object registers a modifier, it is registering mid-flush whether it
  meant to or not.
- Adding the same modifier instance twice is a no-op.

If you tried to assign to the event inside `OnEvent(in T)`, the compiler stops you and the
analyzer (SEB013) points here: convert the listener to `IEventModifier<T>` and move the
assignment into `Modify(ref T)`.
