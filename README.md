# DoW4 Unit Editor

A small, portable Windows tool to **view and change the balance values of Warhammer 40,000:
Dawn of War IV**: units, weapons, buildings, research, upgrades, veterancy and reinforcement.
For skirmish and campaign play against the AI.

> Unofficial fan tool. Not affiliated with KING Art, Deep Silver or Games Workshop.
> The repository contains no game files. The tool reads and changes your own local installation,
> and keeps a backup of every file it touches.

## What it can do

| Area | Examples |
|---|---|
| **Units** | squad size, health per model, armor, invulnerable save, speed, vision, range, upkeep, retreat time |
| **Weapons** | damage, blast damage, armor penetration, range, cooldown |
| **Costs & build times** | per resource (Requisition, Power, Dominion, WAAAGH! threshold …), in every building that builds the unit |
| **Buildings** | health, armor, construction cost |
| **Research & upgrades** | cost, duration, veterancy start level |
| **Veterancy** | XP per level, existing bonuses per level, **new** bonuses (damage, health, armor, armor penetration, invulnerable save, firing rate, accuracy, range, speed, …), **more than 10 levels**, XP factor for extra levels, **extra models on every level-up** |
| **Reinforcement** | seconds per reinforced model, reinforcement cost, field repair/heal amount |
| **Faction-wide** | one percentage for all infantry / vehicles / heroes / buildings / research of a faction – or of **all factions** at once – applied to every variant relative to its own value |

Everything is collected in a plain-text **profile** that can be saved, shared, previewed and
re-applied after game updates.

## Quick start

1. Download `DoW4UnitEditor.exe` (or `DoW4UnitEditor-win-x64.zip`, then unpack it) from the
   [Releases](../../releases) page. It needs no installation and no .NET.
   Put it in its own folder: it keeps its settings, cache, profiles and backups next to itself.
2. Start it. The Steam installation of Dawn of War IV is found automatically. If not:
   **Browse…** → the game folder (Steam: right-click the game → Manage → Browse local files).
3. The first start reads the game data (a few minutes). Later starts use a cache until the game is updated.
4. Pick a faction tile, then a unit, building, research or upgrade. **Double-click a value** to change it.
   Entering the original value again undoes the change.
   Click a faction tile again (or *All factions*) for faction-wide changes.
5. **Profile → Preview changes** (Ctrl+P) shows exactly what will be written.
6. Close the game, click **Apply to game**, start the game. **Restore originals** undoes everything.

> **Online play:** modded files are meant for skirmish and campaign against the AI. Restore the
> originals before playing online: other players have unmodified files, which leads to desyncs or
> failed matchmaking.
>
> **Game updates / "Verify integrity of game files":** Steam replaces the modded files. After an
> update the tool rereads the game data on its next start; then just click *Apply* again.
>
> **Windows SmartScreen** may warn because the exe is not signed: "More info" → "Run anyway".
> To check that your download is the official build, compare its SHA-256 (PowerShell:
> `Get-FileHash DoW4UnitEditor.exe`) with `SHA256SUMS.txt` on the release page.

## Profiles

A profile is a text file with one change per line (Profile → Edit change list, Ctrl+E):

```text
# Ork Boyz: bigger squads, a bit tougher
unit_ork_choppaboy_choppa_default   squad       = 15
md_ork_choppaboy_*                  health      = x1.1

# all Space Marine infantry: 5 % damage per veterancy level, 12 levels
group:spm:infantry                  +DMG/level  = 5%
group:spm:infantry                  levels      = 12

# everyone researches 20 % faster
group:all:general                   research_time = x0.8
```

Values can be set (`15`), multiplied (`x1.5`), added (`+20`, `-5`) or given as a percentage (`5%`).
`*` and `?` work as wildcards. The full reference is in [docs/CHANGE_LIST.md](docs/CHANGE_LIST.md).
Lines that no longer work (e.g. after a game or tool update) are skipped and listed instead of
blocking the profile.

## How it works

Dawn of War IV is a Unity game. Its balance data lives in Unity asset bundles
(`Addressables\Base\*.bundle`) as serialized objects with type information. The tool

1. **scans** the bundles with [AssetsTools.NET](https://github.com/nesrak1/AssetsTools.NET) and keeps
   the relevant objects (`unit_`, `md_`, `vehicle_`, `wpn_`, `vet_`, `bdg_`, `res_`, `upg_`, `abi_` …),
2. **links** them into units → models → weapons, veterancy, build options, research and upgrades,
   and shows the **skirmish values** (the game stores campaign base values plus skirmish overrides),
3. turns the profile into changed objects (**change engine**). Every apply starts from the original
   files, so applying twice is safe and removing a line really removes the change,
4. **writes** the changed values back into copies of the original bundles. New veterancy effects
   and actions are added as new entries. If a bundle does not know an effect type yet, the type
   description is copied from another game bundle.

More detail: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Files next to the exe

| File / folder | Content |
|---|---|
| `settings.json` | game folder, last profile |
| `data_cache.jsonl.gz` | cached game data (rebuilt after game updates) |
| `profiles\` | your profiles, `_autosave.txt` = current state |
| `backup\<game folder>-<id>\` | original game files + `applied.json` (hashes to detect game updates), one folder per game installation |
| `scan_errors.txt`, `crash_log.txt` | only if something went wrong |

The tool writes nowhere else (no installation, no registry, no temp files), apart from the game files it changes on *Apply*.
Restore the originals before deleting the tool folder.

## Building from source

Requires the .NET 10 SDK on Windows.

```text
dotnet publish src/DoW4UnitEditor/DoW4UnitEditor.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

GitHub Actions builds every push: branches get a `preview-<branch>` pre-release, tags `v*` a release.

## Repository layout

```text
src/DoW4UnitEditor/
  Program.cs              entry point, crash log
  Core/                   no UI code
    Scanner.cs            bundles -> data objects (JSON)
    Linker.cs             data objects -> units, buildings, research, upgrades (effective skirmish values)
    ChangeEngine.cs       profile lines -> changed data objects (shortcuts, wildcards, groups)
    VetEffects.cs         veterancy: add/remove effects, number of levels, extra models
    BundleWriter.cs       changed data objects -> bundle files (incl. type import)
    ModManager.cs         backups, apply, restore, game update detection
    CostArray.cs, DumpIO.cs, Model.cs, AppSettings.cs, SteamLocator.cs
  UI/                     WinForms window and dialogs
docs/                     change list reference, architecture
tools/                    original Python command-line tools (UnityPy), see below
```

## Python tools

`tools/` holds the command-line predecessors of the app (Python 3.12 + UnityPy):
`dow4_dump.py` (read the game data), `dow4_mod.py` (apply a change list) and `dow4_link.py`
(reference for the linking). They use the same cache format as the app. The app is the
maintained tool: it supports everything they do and more (groups, veterancy effects).

## Credits

* [AssetsTools.NET](https://github.com/nesrak1/AssetsTools.NET) by nesrak1 (MIT) – reading and writing Unity bundles.
* Warhammer 40,000 and Dawn of War are trademarks of Games Workshop; the game is by KING Art Games / Deep Silver.

## License

The source code of this tool is released under the [MIT License](LICENSE).
It covers only the code in this repository – no game files or game data are included or licensed.
This is an unofficial fan project, not affiliated with or endorsed by Games Workshop, KING Art Games or Deep Silver.
