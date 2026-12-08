# Publishing from jobs

Declare the event `Native` — its ingress queue becomes a `NativeQueue<T>` that Burst jobs
can write to concurrently:

```csharp
[Event(GamePhases.Physics, EventStorage.Native)]
public struct HitEvent { public int EnemyId; public float Damage; }
```

`Native` requires the declaring assembly to reference `Unity.Collections` (SEB901 checks),
and every field must be unmanaged (SEB005 checks).

## The producer contract

```csharp
struct ScanJob : IJobParallelFor
{
    [WriteOnly] public NativeQueue<HitEvent>.ParallelWriter Hits;
    public void Execute(int i) => Hits.Enqueue(new HitEvent { EnemyId = i });
}

var job = new ScanJob { Hits = Events.Hit.AsParallelWriter() };
Events.Hit.ScheduleProducer(job, enemies.Length, 64);
```

`ScheduleProducer` schedules the job **and registers its handle** so the drain point can
complete it before reading the queue. That is the entire thread-safety story — no locks,
no completion calls in your code.

If you schedule manually, registering the handle is on you:

```csharp
var handle = job.Schedule(deps);
Events.Hit.AddProducer(handle);
```

Skipping `AddProducer` is a race between your job and the drain — the safety system will
throw in dev builds.

After drain, native events flow through the same bus as everything else: same phase rules,
same modifiers, same listeners. `Publish` from the main thread also still works for a
`Native` event — the ingress queue is only for jobs.

## Rules

- **Do not cache a `ParallelWriter` across frames.** Get it fresh each time you schedule.
  The queue is disposed and recreated around domain reloads and shutdown; a stale writer
  is a use-after-free.
- Producers scheduled this frame are completed at the event's flush point in the same frame
  (or the next one, if you schedule after that point has passed — same rule as any publish).
- Keep native event structs small (SEB011 warns above 64 bytes) — they are copied twice.
