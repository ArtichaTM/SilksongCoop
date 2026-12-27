# TakeCrawbellCurrency [note by main 2026-12-27]
PlayMaker action used by `Crawbell` (`Belltown`, `Belltown_Room_Spare`). `GameManager.TimePasses()` advances `PlayerData.CrawbellTimer` and fills `CrawbellCurrency[0..1]` up to `CrawbellCurrencyCaps` while toggling `CrawbellCrawsInside` (never ticks per frame).
`TakeCrawbellCurrency` copies `CrawbellCurrency[0..1]` into FSM ints, zeroes both arrays, and the FSM then adds the totals via `AddCurrency`. State `Inactive` disables the interactable and `New Plink`; `Inert` disables the interactable before installation.
