# Changelog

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
