---
trigger: model_decision
description: Apply when investigating or fixing the 2nd player (Puppet) appearing semi-transparent or editing Puppet.cs rendering/cloak tinting.
---

# partner-transparency-bug

The 2nd player (`Puppet._body` in `src/SilksongCoop/Game/Puppet.cs`) renders ~50% transparent/faded in-game even while the local Hornet right beside her is 100% opaque (observed 2027-01-02; mask, eyes, blue cloak, legs, and needle are all uniformly ~50% blended with the background). The user wants her much less transparent (or opaque — asked "if it's 50%, make it 75%, if it's 30%, make it 60%").

Already checked and ruled out (do not repeat):

- Intentional alpha / config: `CoopConfig.Tint` is `new(0.55f, 0.85f, 1f, 1f)` (`8CD9FFFF` in both Steam and GOG `articha.silksongcoop.cfg`). `HeroSync` sends `body.color.a = 1.00`. On the receiver, `_body.color` is `RGBA(1, 1, 1, 1)`, `sharedMaterial.color` is `RGBA(1, 1, 1, 1)`, and `sharedMesh.colors32[0]` is `RGBA(255, 255, 255, 255)`.
- Z offset / room haze: changing `_z` from `hero.z + 0.001f` (`0.0050`) to `hero.z + 0.0001f` (`0.0041`) made no difference. An overlap scan confirmed no fog/haze sits between `0.0040` and `0.0041` (`ant_fog` is at `-4.68`, `haze5` at `-2.38`, `HeroLight` at `0.0352`).
- GameObject layer / sorting: copying `hero.gameObject.layer` (`9 (Player)`) and matching `Default(0)/0` in `CopySorting` made no difference.
- `CharacterTint` (`_CharacterTintColor` / `_AmbientLerp`): local hero had `hasCt=False`, `charTint=(0,0,0,0)`, `ambient=0.00`; setting `_CharacterTintColor = Color.white` on `_bodyRenderer`'s `MaterialPropertyBlock` made no difference.
- Declared Float/Range/Color shader properties on `Sprites/Default-ColorFlash` (`q=3000`): the only difference between hero and puppet was `_HueShift` (`hero=0.00`, `puppet=0.56`) and keyword `CAN_HUESHIFT` (`hero` had `[IS_CHARACTER,IS_HERO]`, `puppet` had `[CAN_HUESHIFT,IS_CHARACTER,IS_HERO]`).

Remaining untested leads to try first next time:

- A/B test bypassing `PaintCloak` (use unmodified `sharedMaterial`) to confirm whether cloning the material or enabling `CAN_HUESHIFT` on `Sprites/Default-ColorFlash` causes the translucency.
- Local hero has `heroMr.HasPropertyBlock() == true`; test copying `heroMr.GetPropertyBlock` verbatim onto `_bodyRenderer` (or inspecting what undeclared/non-float/color property is in it).
- Compare `MeshRenderer` / `tk2dSprite` fields on the prefab hero vs runtime `AddComponent<tk2dSprite>()`.

**Why:** diagnosing this over multiple F6 reload cycles took too long; keep the ruled-out checks so we start straight from the remaining leads next time.
**How to apply:** start from the remaining untested leads above; do not re-check alpha, Z, layer, or `_CharacterTintColor`.
