# SilkGrubCocoon [note by agent 2.06]
C# breakable cocoon hit with the nail: each hit gives the hero silk (HeroController.SilkGain), after hitsToBreak it breaks, flings a CollectableItem pickup, shakes camera, optionally sets/unsets PlayerData bools, and saves broken state in a PersistentBoolItem.
Touches: hero silk, item drop, PlayerData bools, persistent scene bool.
Hit wiring [main 2026-12-27]: all 34 SilkGrubCocoon instances receive hits via a child `HitRigidbody2D` whose `OnHit` UnityEvent calls `SilkGrubCocoon.WasHit()`. `hitsLeft` is in-memory only (not saved in a persistent int); only `isBroken` is persisted via `PersistentBoolItem`. `WasHit()` calls parameterless `HeroController.instance.SilkGain()`.
