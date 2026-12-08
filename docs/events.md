# Writing an event struct

Three sentences:

> If your event only has fields, you don't need to do anything — `in` never copies on field reads.
>
> If you add a **method or property** to an event, mark it `readonly` (the code fix does it for you).
>
> `readonly struct` is optional — and it costs you the `new Foo { X = 1 }` initializer syntax.

```csharp
[Event]
public struct DamageEvent
{
    public int Amount;
    public int TargetId;

    public readonly bool IsLethal(int hp) => Amount >= hp;
}
```

An honest note: listeners receive events as `in T` because it makes immutability a
**compile-time guarantee** — assigning to `e.Amount` inside `OnEvent` is a compiler error,
not an undefined-behavior surprise. It was not chosen for speed; for very small structs,
`in` is actually a hair slower than passing by value.

If you find yourself wanting to *change* the event before others see it, that is a
modifier's job: [modifiers.md](modifiers.md).
