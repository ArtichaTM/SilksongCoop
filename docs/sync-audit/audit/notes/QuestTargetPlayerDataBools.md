# QuestTargetPlayerDataBools [main 2026-12-27]
SavedItem asset used by quest-tracked world rescues (such as `Flea Rescue Scared` in `Shadow_28`) via PlayMaker `SavedItemGetV2` and `CheckQuestPdSceneBool`.
`Get(showPopup)` resolves the current scene name into `pdFieldTemplate` and idempotently sets that `PlayerData` bool to `true`, so repeated calls in the same scene do not double-count.
