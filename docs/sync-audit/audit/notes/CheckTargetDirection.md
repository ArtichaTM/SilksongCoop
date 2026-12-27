# CheckTargetDirection (PlayMaker action) [note by main 2026-12-27]
Compares `self` and `target` positions and fires `leftEvent`/`rightEvent`/`aboveEvent`/`belowEvent`. When `target.Value` is null, `OnEnter` calls `Finish()` without firing any directional event.
States with only directional transitions and no `FINISHED` fallback (such as `Enemy Break Cage` `Hit Dir`, which reads `Damager` stored by `ReceivedDamage`) stall permanently if entered when the stored target GameObject is null.
