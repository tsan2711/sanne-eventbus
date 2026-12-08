# 3. Damage Pipeline

Modifiers transform an event **before any listener sees it** — shield absorbs, then armor
halves, then the health listener receives the final value. The order comes from
`[EventModifier(0)]` and `[EventModifier(10)]`, not from registration luck.

The listener still receives `in T` — read-only. All mutation lives in the modifier chain.

**Run it:** empty scene → empty GameObject → add `DamagePipelineSample` → Play.
