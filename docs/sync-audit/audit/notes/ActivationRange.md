# ActivationRange [note by agent 2.06]
C# trigger volume that activates its child objects when anything enters its collider and deactivates them on exit (or the reverse with reverseActivation). Used to switch enemy/prop groups on only near the player.
Touches: only child GameObject active flags; no PlayerData.
Gameplay vs audio uses [main 2026-12-27]: across the game, 13 instances exist — gameplay ones gate `Enemy Bool Setter` FSMs (`Dock_02b`, `Dock_03`), `SendEnemyMessageTrigger` (`Song_01`), or `HealthManager` enemy groups (`Memory_Coral_Tower`), while audio-only ones gate `AudioSource` / `MusicSnapshotMarker` (`Room_Forge`, `Song_10`, `Clover_04b`).
