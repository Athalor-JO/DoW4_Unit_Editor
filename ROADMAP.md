# Roadmap

## v0.5 (branch `phase5-vet-effects`)

- [x] **Add / remove veterancy effects** – `vet_x +DMG/level = 5%`, `vet_x -DMG/level = 0`,
      explicit lists `= 0,0,1,1,1,2,2,2,3,3`; UI rows "Add veterancy effect" per unit
- [x] Effect types are copied from a donor bundle when the unit's bundle does not know them
      (e.g. damage for Orks / Necrons / AdMech)
- [x] Faction-wide veterancy effects (faction overview: "Veterancy: DMG per level" etc.)
- [x] WAAAGH! in costs = unlock threshold (shown as "needed"); skirmish overrides keep unlisted resources
- [ ] **In-game test**: same-bundle effect (SPM DMG on a unit without it), then foreign type (Ork DMG)
- [ ] Verify which effects really work (ARMOR, AP, INVULN, MODELS are guesses from other buffs)
- [ ] Steam folder auto-detection
- [ ] "What does my profile change?" diff view before Apply
- [ ] Check file size after Apply (LZ4 fallback)
- [ ] Tests in CI against a small dump

## Later

- WAAAGH! / Noosphere as unlock thresholds: show and edit the threshold values
- BepInEx inspection plugin for config.dat contents (in memory, no decryption)
- Python tool (`tools/dow4_mod.py`) does not know `group:` and vet effects yet
