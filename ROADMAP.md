# Roadmap

## v0.5 (branch `phase5-vet-effects`)

- [x] **Add / remove veterancy effects** – `vet_x +DMG/level = 5%`, `vet_x -DMG/level = 0`,
      explicit lists `= 0,0,1,1,1,2,2,2,3,3`; UI rows "Add veterancy effect" per unit
- [x] Effect types are copied from a donor bundle when the unit's bundle does not know them
      (e.g. damage for Orks / Necrons / AdMech)
- [x] Faction-wide veterancy effects (faction overview: "Veterancy: DMG per level" etc.)
- [x] WAAAGH! in costs = unlock threshold (shown as "needed"); skirmish overrides keep unlisted resources
- [x] In-game (SPM): research speed, veterancy XP, changing an existing effect (DMG) work
- [x] Fix: imported ref types crashed the game on start (FIRERATE for SPM) - a ref type's
      ScriptTypeIndex is its own position in RefTypes, not a ScriptTypes index
- [x] Faction overview shows the vanilla veterancy effects per group; editing sets all files
- [x] In-game (SPM): fixed type import works (FIRERATE), faction-wide flat changes work
- [x] In-game: more than 10 levels does not crash, HP keeps scaling; level icon above 10 is blank
- [x] In-game: MODELS (ModelCount) effect has no effect
- [x] Removed: MODELS vet effect (no effect), xp_gain (data unused)
- [ ] XP factor for extra levels (`levels_xp = 1.2`) - test
- [x] Extra models per level-up works in game (spawn immediately, reinforce like vanilla)
- [ ] (was TEST) extra models per level-up (`models_per_level = 1`, AddDefaultModelToUnitActionConfigData in LevelUpEffects)
- [ ] Level icons above 10 (UI sprite atlas, not in the scanned data)
- [x] More veterancy levels (`vet_x levels = 12`, `group:<fac>:infantry levels = 12`) - in-game test
- [ ] Reinforcement: seconds per model / cost share / heal-repair amount of the reinforcement
      abilities (`abi_*_reinforcement*`: spawn_interval, reinforce_cost, aid; group fields
      reinforce_time, reinforce_cost, repair) - in-game test
- [ ] Verify which effects really work (ARMOR, AP, INVULN, MODELS are guesses from other buffs)
- [ ] Steam folder auto-detection
- [ ] "What does my profile change?" diff view before Apply
- [ ] Check file size after Apply (LZ4 fallback)
- [ ] Tests in CI against a small dump

## v0.6 (towards 1.0)

- [x] Old profiles: lines that no longer work are skipped and listed instead of blocking Apply
- [x] Profile → Preview changes (Ctrl+P), skipped lines shown before Apply
- [x] Steam folder auto-detection (registry + libraryfolders.vdf)
- [x] crash_log.txt for unexpected errors
- [x] README: online play, game updates / verify files, SmartScreen
- [x] "TEST" label removed from extra models per level-up
- [x] "All factions" tile: faction-wide changes for every faction at once (`group:all:<category>`)
- [ ] In-game tests: reinforcement, levels_xp, heroes category, Ork DMG (type import outside SPM), ARMOR/AP/INVULN
- [ ] Game update / verify-files round trip tested
- [ ] Merge to main, release v1.0.0

## Later

- WAAAGH! / Noosphere as unlock thresholds: show and edit the threshold values
- BepInEx inspection plugin for config.dat contents (in memory, no decryption)
- Python tool (`tools/dow4_mod.py`) does not know `group:` and vet effects yet
- [x] Heroes (mounted or not) are their own category: unit list groups and faction overview
