# 1. Basic

The tier-0 API and nothing else: `[Event]` on a struct, `Events.CoinCollected.Publish`,
`Subscribe`/`Unsubscribe` in `OnEnable`/`OnDisable`, `OnEvent(in T)`.

No phases, no configuration, no scene wiring — publisher and listener never reference
each other.

**Run it:** empty scene → empty GameObject → add the `BasicSample` component → Play.
