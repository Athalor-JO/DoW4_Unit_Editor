# DoW4 Unit Editor (unofficial)

A small Windows tool to browse – and later edit – unit, building, research and upgrade
stats of **Warhammer 40,000: Dawn of War IV** for skirmish and campaign play.

> Unofficial fan tool. Not affiliated with KING Art, Deep Silver or Games Workshop.
> It contains no game files: it reads your own installation locally.
> Modified files are for skirmish/campaign only – restore the originals before playing online.

## Status

| Phase | Content | State |
|---|---|---|
| 1 | Read & link game data (units → models → weapons, veterancy, build costs, research …) | done |
| 2 | Read-only browser UI | done |
| 3 | Editing, profiles, apply / restore | done |
| 4 | Faction-wide changes (infantry / vehicles / buildings) | done |
| 5 | Add / remove veterancy effects | **in test** – see [ROADMAP.md](ROADMAP.md) |

## Download

Every push builds a single-file `DoW4UnitEditor.exe` (no installation, no .NET needed):

* **Releases** → the newest `preview-…` pre-release, or
* **Actions** → latest run → *Artifacts*.

## Usage

1. Start `DoW4UnitEditor.exe` – it is portable, put it in any folder.
2. The Steam installation is found automatically. Otherwise **Browse…** → select the Dawn of War IV
   folder (the one containing `version.txt`; in Steam: right-click the game → Manage → Browse local files).
3. The first scan reads all asset bundles (a few minutes) and stores `data_cache.jsonl.gz`
   next to the exe. Later starts use the cache until the game is updated.
4. Pick a faction tile, then a unit / building / research / upgrade.
5. Double-click a value to change it. Changes are collected in a change list
   (Profile → Edit change list, also supports wildcards like `unit_ork_*_default armor = +1`).
6. **Profile → Preview changes** (Ctrl+P) lists what the profile changes, without writing anything.
7. **Apply to game** writes the changes; **Restore originals** puts the original files back.
   Originals are kept in `backup\` next to the exe. Profiles are saved in `profiles\`.
   Lines of a profile that no longer work (e.g. after a tool update) are skipped and listed.

> **Online play:** modded game files are for skirmish and campaign against the AI. Restore the
> originals before playing online – other players have unmodified files, which leads to desyncs
> or failed matchmaking.
>
> **Game updates / "Verify integrity of game files":** Steam replaces the modded files with
> originals. After a game update the tool rescans on its next start; in both cases simply apply
> your profile again (the tool takes the new files as its new originals).
>
> **Windows SmartScreen** may warn because the exe is not signed: "More info" → "Run anyway".

**Veterancy:** below a unit's veterancy rows, *Add veterancy effect* lists effects the unit does
not have yet (damage, armor, armor penetration, firing rate, …). Enter a value per level to add one.
If the unit's file does not know the effect type yet, the tool copies the type description from
another game file. You can also raise the number of levels (above 10 the level icon stays blank),
let extra levels need more XP (*XP factor for extra levels*) and add models on every level-up.
The faction overview offers all of this for infantry, vehicles and heroes at once.

Shown values are the **skirmish values** (the game's skirmish overrides applied);
where they differ, the base value is shown as a note. A skirmish cost override only patches
the resources it lists; the others keep their base value. WAAAGH! in a cost list is an unlock
threshold (like the AdMech noosphere level), it is not spent.

The tool writes only into its own folder (`settings.json`, `data_cache.jsonl.gz`,
`scan_errors.txt`, `crash_log.txt` if something goes wrong, `profiles\`, `backup\`) and – on Apply – into the bundle
files it changes. Restore originals before deleting the tool folder.

## Repository layout

```
src/DoW4UnitEditor/      C# WinForms app (.NET 8, AssetsTools.NET)
  Core/Scanner.cs        reads bundles -> data objects
  Core/Linker.cs         links units, models, weapons, veterancy, buildings, research
  Core/DumpIO.cs         cache file (same format as tools/dow4_dump.py)
  UI/MainForm.cs         the window
tools/                   Python reference tools (dump, link, command-line mod tool)
.github/workflows/       build of the exe on GitHub Actions
```

## Python tools

`tools/` contains the original command-line tools (Python 3.12 + UnityPy). They use the
same cache format, so `dow4_mod.py` can work with the app's `data_cache.jsonl.gz`
(rename it to `dow4_dump.jsonl.gz`). See the docstrings in each script.

## Project knowledge

Findings about the game data (prefixes, overrides, veterancy, WAAAGH! thresholds …) and the overall
project state are kept in the claude.ai project "DOW4 Modding" (`DoW4_Modding_Wissen.md`), not in
this repository. This repository holds the tool: code, `README.md`, `ROADMAP.md`.
