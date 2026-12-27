# DropFloorBreaker [note by agent 2.11]
Collapsing tower stalactite/floor: Break() (called from a Breakable/trigger) makes the rigidbody fall, breaks floor segments at Y thresholds and activates a camlock; Broken() restores the final state on load. Has a PersistentBoolItem, so the collapse is a one-time persistent event.
Touches: scene geometry, camlock, persistent scene bool.
Wiring [main 2026-12-27]: All 3 uses (`Coral_35b` ×2, `Memory_Coral_Tower` ×1) are driven by a child `Coral_Tower_Collapse_Stalactite` `Breakable` whose `onBreak` invokes `Break()` live and whose `onBroken` (together with the parent `PersistentBoolItem`) invokes `Broken()` on room load.
