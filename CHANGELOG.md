# Changelog

## 1.0.1

Safety and housekeeping release, no new features.

* **Backups per game folder:** each game installation gets its own backup folder, so switching
  between two copies (e.g. a test copy and the Steam installation) no longer mixes up their
  originals. Existing backups are moved automatically.
* **Safer state file:** `applied.json` is written atomically. If it is damaged, or a backup exists
  without a record, apply and restore are blocked with instructions instead of treating a modded
  file as the original.
* **Value checks:** `NaN`, `Infinity` and absurd values (above 1,000,000,000) are rejected; values
  outside the range of an integer field are limited to that range (with a note) instead of wrapping
  around.
* Apply stops before writing anything if a game file is in use (game still running).
* Bundle paths from the state file are checked to stay inside the game and backup folders.
* The scan skips the editor's own backups if the editor was put inside the game folder.
* Change preview: the XP factor line (`levels_xp`) now shows the final XP of every level, split into
  vanilla and extra levels; a file in two groups (e.g. a hero that also counts as infantry) is listed once.
* Faction-wide veterancy changes: a veterancy file now belongs to the category of its skirmish units.
  Before, the Last Stand copies of the Mekboy, Datasmith and Imperial Commander put these heroes'
  files into the infantry group as well (so e.g. `group:ork:infantry models_per_level` also gave the
  Mekboy extra models). Note: in skirmish the Imperial Commander and Veteran use `vet_imp_sentinel`,
  so that file is in both the heroes and the vehicles group.
* **Build:** .NET 10 (the bundled .NET 8 runtime is out of support since November 2026); nothing is
  unpacked to `%TEMP%` any more; file details (description, copyright) in the exe; exact library
  version; SHA-256 checksums on every release.
* MIT license.

## 1.0.0

First complete version.

* **Browse** units, models, weapons, buildings, research and upgrades of all five factions with
  their effective skirmish values (campaign base values shown as notes).
* **Edit** by double-click. All changes go into a text profile (save, open, edit, preview).
* **Apply / restore** with automatic backups. Each apply starts from the originals. Game updates
  and "verify files" are detected.
* **Faction-wide changes** for infantry, vehicles, heroes, buildings and research, per faction or for
  all factions at once.
* **Veterancy:** XP per level, change, add and remove bonuses (damage, health, armor, armor
  penetration, invulnerable save, firing rate, accuracy, range, vision, speed, cooldown, damage
  taken, healing), more than 10 levels with an XP factor, extra models on every level-up.
* **Reinforcement:** seconds per model, cost share, field repair / heal amount.
* Old profiles keep working: lines that no longer apply are skipped and listed.
* Steam folder detection, crash log, single-file exe built by GitHub Actions.

### Tested in game

* Skirmish with Space Marines, Orks and Adeptus Mechanicus: unit and weapon values, costs,
  research time, veterancy XP, existing and new veterancy bonuses (DMG, FIRERATE, ARMOR, AP,
  INVULN), more than 10 levels, XP factor, extra models per level-up, faction-wide changes.
* A game update: the data was reread and the profile applied again without problems.
* Not yet explicitly verified in game: reinforcement values, the heroes category, the
  "All factions" tile (they use the same, tested mechanisms).

### Known limitations

* Above level 10 the veterancy icon stays blank (it lives in the UI assets, not in the data).
* The `ModelCount` veterancy stat has no effect in the game, so it is not offered.
* Reinforcement abilities are shared by many units: changing one affects all units that use it.

## Development history

* 0.6 – heroes category, "All factions" tile, lenient profiles, preview, Steam detection, crash log
* 0.5 – veterancy effects (incl. type import from other bundles), more levels, extra models, reinforcement
* 0.4 – faction-wide changes
* 0.3 – editing, profiles, apply / restore
* 0.2 – read-only browser
