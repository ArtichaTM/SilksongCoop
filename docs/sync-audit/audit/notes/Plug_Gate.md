# Plug_Gate [main 2026-12-27]
Large circular plug gate with `PlayMakerFSM` (`Animation`) and `PersistentBoolItem` (3 scenes: `Song_11`, `Library_11b`, `Library_12`). Not opened by the nearby propeller: it owns its own child `Active/Lever` (`Lever` component) which sends `OPEN` to break the gate pieces and persist the opened state.
