# TrapBridgeFlip [note by agent 2.13]
TrapBridge subclass: Open() plays a flip animation (direction chosen by which side of the bridge the LOCAL hero stands on), then swaps closed/opened collider sets and toggles activateOnOpened objects. No PlayerData.
Coop: opened by a trigger or lever in one game only; the flip direction depends on the local hero position.
[main 2026-12-27] Verified in `TrapBridgeFlip.cs` / `TrapBridge.cs` (2 scenes: `Song_04`, `Library_07`): driven by child `Lever` components (`lever_left`, `lever_right`), inherits `TrapBridge.insideTracker` (only holds open while the local hero stands inside the trigger), and picks left/right flip animation via `IsHeroOnLeft()`.
