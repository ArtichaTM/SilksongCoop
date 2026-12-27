# DistanceWalkServitor / ChaseObjectWisp / WispBuzz / SetPositionToObject [note by main 2026-12-27]
Enemy AI targeting actions that read the hero from an FSM variable:
- `DistanceWalkServitor` (`DoWalk`, field `target`): walks to keep a fixed X distance from the target (`Weaver Servitor Large` in `Peak_*`, `Weave_*`, `Abyss_*`).
- `ChaseObjectWisp` (`DoChase`, field `target`) and `WispBuzz` (`DoBuzz`, field `followTarget`): wisp homing and buzz follow.
- `SetPositionToObject` and `SetPositionToObject2D` (`DoSetPosition`, field `targetObject`): used both by enemies to place aim/teleport markers on the hero (`Weaver Servitor Large/Head`, `Spinner Boss` DashSlash Aim, `Grasshopper*`, `Rosary Thief`, `Roachfeeder*`, `Lost Lace Boss`) and by capture/cutscene states to snap a `*Dummy*` object onto the local hero (`Spinner Boss` `Hornet Dash`, `Swamp Barnacle`, `Lost Lace Boss` `Circle Slash Catch`).
