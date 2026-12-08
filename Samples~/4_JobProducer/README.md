# 4. Job Producer

A `Native` event published from inside an `IJobParallelFor`: 10,000 agent positions scanned
in parallel every frame, hits enqueued through `AsParallelWriter()`.

The two lines that make it safe:

```csharp
Alerts = Events.ProximityAlert.AsParallelWriter();
Events.ProximityAlert.ScheduleProducer(job, AgentCount, 64);
```

`ScheduleProducer` registers the job handle so the drain point completes it before reading —
no race, no manual `Complete()`. After drain, the events go through the same bus as every
managed event: same listener API, same phase rules.

Never cache the `ParallelWriter` across frames — get it fresh each schedule ([docs/jobs.md](../../docs/jobs.md)).

**Run it:** empty scene → empty GameObject → add `JobProducerSample` → Play.
