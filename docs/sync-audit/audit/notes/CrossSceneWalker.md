# CrossSceneWalker [note by agent 2.09]
Fisher NPC that walks between scenes on a global clock: static Tick() advances PlayerData FisherWalkerTimer (0..68.5, with random 60-120 s idle at each end) while a scene with a walker is loaded; position is derived from the timer. Talking pauses the walker (PauseWalker/ResumeWalker).
Touches only PlayerData timer/direction/idle fields; no hero targeting.
Serialized frame timers [main 2026-12-27]: `FisherWalkerTimer`, `FisherWalkerIdleTimeLeft`, and `FisherWalkerDirection` are public serialized `PlayerData` fields mutated every frame by `CrossSceneWalker.Tick()`. `Update()` only calls `walker.StartWalking(num, dir)` when `isInRange` transitions from false to true, so overwriting the timer mid-scene does not reposition an already-walking NPC.
