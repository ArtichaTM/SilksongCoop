# ActivateRandomChild [note by main 2026-12-27]
`OnEnable()` calls `DoActivateRandomChildren()`, picking one index in `children` (or direct `transform` children when `getChildren` is set) via `UnityEngine.Random.Range(0, children.Length)` and activating it (disabling siblings when `disableOthers` is true).
Most uses are cosmetic barrel variants (`brk_barrel_*`) or caravan giant-flea poses, while gameplay uses pick active encounters or traps on room load (`Coral_38` `Conch Driller Scene` Pattern A/B, `Crawl_01`/`03`/`05`/`09` `Crypt Worms`, `Clover_02c` `Lilypad Plat Trap 1`).
Touches: child `GameObject.SetActive` only; no PlayerData, no persistence.
