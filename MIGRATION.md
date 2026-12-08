# Migrating

## beta.4 → beta.5: Zenith trở thành Sanne

Đây thuần tuý là đổi tên — không có thay đổi hành vi nào đi kèm. Nhưng nó chạm vào package id,
namespace và mã chẩn đoán, nên phải làm đủ cả ba.

**1. Cài lại package.** Package Manager coi `com.sanne.eventbus` là package hoàn toàn khác, không
nâng cấp tại chỗ được. Gỡ `com.zenith.eventbus`, rồi thêm:

```
https://github.com/tsan2711/sanne-kit.git?path=Packages/com.sanne.eventbus#v2.0.0-beta.5
```

**2. Đổi namespace và tên kiểu.** Chạy tìm-thay trên toàn project:

| Cũ | Mới |
|---|---|
| `using ZenithEventBus;` | `using Sanne.EventBus;` |
| `ZenithEventBus.*` (tên đầy đủ) | `Sanne.EventBus.*` |
| `ZenithTest` | `SanneTest` |
| `ZenithListenerLeakException` | `SanneListenerLeakException` |

Trong asmdef của bạn, mục `references` phải đổi `ZenithEventBus` → `Sanne.EventBus`
(và `.Editor` / `.TestSupport` tương ứng).

**3. Đổi mã chẩn đoán `ZEB` → `SEB`.** Số giữ nguyên — `ZEB021` chính là `SEB021`. Chỗ cần sửa là
mọi nơi bạn *tắt* cảnh báo, vì mã cũ không còn khớp gì nên cảnh báo sẽ im lặng bật lại:

```csharp
#pragma warning disable ZEB008   →   #pragma warning disable SEB008
```

Kiểm cả `.editorconfig`, `.globalconfig` và rule set nếu có dòng `dotnet_diagnostic.ZEBxxx`.

**4. Nếu bạn dò PlayerLoop theo tên node.** Các node đổi `ZenithEarlyUpdate` → `SanneEarlyUpdate`,
tương tự cho `Update` / `FixedUpdate` / `LateUpdate`. Code dùng API bình thường không bị ảnh hưởng.

---

# Migrating v1 → v2

v2 is a rewrite of the dispatch core. The compiler catches most call-site changes;
this page lists every rename plus the behavior changes that won't show up as errors.

Already on a 2.0.0 beta? Skip to [Between the betas](#between-the-betas) — nothing has broken
since beta.1.

## API changes

| v1.0.0 | v2.0.0 | Notes |
|---|---|---|
| `[EventFlushOrder(phase)]` | `[Event]` — phase **optional** | Most events don't need a phase |
| `[EventFlushOrder(phase, batched: true)]` | `[Event(phase, EventStorage.Native)]` | |
| `IEventListener<T>.OnEvent(ref T)` | `OnEvent(in T)` | Mutating the event in a listener is now a **compile error**; use a modifier ([docs/modifiers.md](docs/modifiers.md)). Field-only events are otherwise unaffected |
| — | `IEventModifier<T>.Modify(ref T)` + `[EventModifier(n)]` | New — the sanctioned way to transform events |
| `BatchedEventBus<T>` | `JobIngress<T>` (internal path) | Renamed **and narrowed** — no `Subscribe` on it anymore |
| `BatchedEventBus<T>.Subscribe(...)` | `Events.X.Subscribe(...)` | One place to subscribe, regardless of storage |
| `GetParallelWriter()` | `AsParallelWriter()` + **`AddProducer(handle)`** | `AddProducer` is mandatory; `ScheduleProducer` does both |
| `EventBus<T>.Publish(...)` | `Events.X.Publish(...)` | Direct calls still compile with an `[Obsolete]` warning |
| `EventBusDriver` MonoBehaviour | gone — PlayerLoop | Delete the `[Sanne_EventBus_Driver]` GameObject |
| `EventBusDriver.Register(a, b, c)` | `RegisterPhase` / `RegisterLifecycle` / `RegisterPipeline` | Internal API, generated code only |
| `EventBus<T>.Reset()` | `EventBus<T>.Clear()` | |
| `EventBus<T>.Flush()` → `void` | → `bool` | Needed by the cascade loop |
| — | `[EventPhaseSet]` enum (optional) | Undeclared → `Default` (500), LateUpdate |

## Behavior changes (no compile error — read these)

- **Publishing from `LateUpdate()` is now processed the same frame.** v1 flushed before user
  `LateUpdate`, silently delaying those events one frame.
- **Same-phase cascades always complete in one frame.** v1 depended on alphabetical type order.
- **Unsubscribe during a flush takes effect immediately.** v1 delivered the rest of the queue
  to the removed listener.
- Listener order follows registration order, which after removals is not something to rely on.
  When two listeners of one event genuinely need an order, say so with `[ListenerOrder(n)]`
  ([docs/phases.md](docs/phases.md#ordering-guarantees)) rather than depending on spawn order.
- Nested `Flush()` throws instead of undefined behavior.
- A throwing listener no longer wedges the bus, and no longer kills the listeners after it.
- `Native` events go through the same `EventBus<T>` after drain — one bus, one set of rules.

## Suggested path

1. Update the package; fix the compile errors using the table above (mostly mechanical).
2. Grep for `GetParallelWriter` — each site needs `AddProducer`/`ScheduleProducer` (the v1
   pattern was a data race; v2 makes the fix mandatory).
3. Delete the driver GameObject from your scenes.
4. Play with the console open: dev-build runtime checks (destroyed listeners, runaway queues,
   non-convergent cascades) will point at anything left.

## Between the betas

Nothing breaks going from beta.1 to beta.3. Everything below is opt-in, except two things that
used to fail quietly and now speak up.

### beta.1 → beta.2

- **Tests.** Reference `Sanne.EventBus.TestSupport` and use `SanneTest.FlushFrame()` /
  `FlushPhase()` / `ResetAll()` instead of poking `EventBus<T>` directly or reaching into the
  generated orchestrator through `InternalsVisibleTo`. If your test harness re-implemented the
  cascade loop, delete it — that copy could drift from the generator's `MaxRounds`.
- **`[AutoSubscribe]`.** Optional. Existing manual `Subscribe`/`Unsubscribe` code keeps working
  untouched; nothing is deprecated.
- **Off-thread calls are rejected and logged** in the editor and development builds instead of
  corrupting the queue. Code that was already doing this was already broken — it just never said
  so. Publishing from a job remains supported through `EventStorage.Native`.
- **SEB015** turns a previously silent facade drop into a compile error. It only fires where two
  events were genuinely competing for one `Events.<Name>`, and one of them had no facade at all.

### beta.2 → beta.3

- **A throwing listener now behaves the same in a release build as it did in the editor.** Until
  beta.3 the `try/catch` was editor-only, so in a shipped build one exception dropped the rest of
  that event's queue *and every later phase of that tick site for the frame*. If you shipped a
  beta.1 or beta.2 build, this is the one change worth taking. Nothing to do at the call site.
- **`[ListenerOrder(n)]`.** Optional, and free while unused — the sorted insertion path is never
  entered until some listener actually carries the attribute.
- **SEB019 and SEB020** are new warnings. SEB019 can fire on existing code that publishes from
  `LateUpdate` into an earlier tick site; that code was already a frame late, so a new warning
  here is a found bug rather than churn. Suppress it at the call site if the delay is intended.
- **`EventPipelineEntry` takes one more constructor argument.** Generated code calls it, so a
  recompile covers it — unless you constructed one by hand, which nothing is expected to do.
