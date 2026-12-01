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
| 2 | Read-only browser UI | **in progress** |
| 3 | Editing, profiles, apply / restore | planned |
| 4 | Release builds | planned |

## Download

Every push builds a single-file `DoW4UnitEditor.exe` (no installation, no .NET needed):

* **Releases** → the newest `preview-…` pre-release, or
* **Actions** → latest run → *Artifacts*.

## Usage (phase 2)

1. Start `DoW4UnitEditor.exe` – it is portable, put it in any folder.
2. **Browse…** → select the Dawn of War IV folder (the one containing `version.txt`;
   in Steam: right-click the game → Manage → Browse local files).
3. The first scan reads all asset bundles (a few minutes) and stores `data_cache.jsonl.gz`
   next to the exe. Later starts use the cache until the game is updated.
4. Pick a faction tile, then a unit / building / research / upgrade.

Shown values are the **skirmish values** (the game's skirmish overrides applied);
where they differ, the base value is shown as a note.

The tool writes only into its own folder (`settings.json`, `data_cache.jsonl.gz`,
`scan_errors.txt`). Delete the folder to remove it completely.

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
