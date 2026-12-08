# 2. Phase Cascade

A small bullet game where a full reaction chain completes in one frame:

bullet hits → `EnemyDamagedEvent` → `EnemyDiedEvent` → `ScoreChangedEvent` → HUD update

`GamePhases.cs` declares the phase set: `Combat = 10` flushes before `State = 20`, so
combat resolution always precedes score/state changes — across every system and assembly,
with no `ScriptExecutionOrder` hacks.

**Run it:** open the scripts, then create a scene with a `GameManager` — or just read
`ScoreSystem.cs` and `HUDController.cs` for the pattern: each system only knows the events,
never the other systems.
