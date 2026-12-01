# Architecture

```text
 game folder                                   tool folder
 Addressables\Base\*.bundle ──► Scanner ──► data_cache.jsonl.gz
                                   │
                                   ▼
                             data objects (JSON per MonoBehaviour)
                                   │
            profile (text) ──► ChangeEngine ──► changed data objects ──► Linker ──► preview in the UI
                                   │
                                   ▼
 backup\*.bundle (originals) ──► BundleWriter ──► Addressables\Base\*.bundle (modded)
                                   ▲
                              ModManager (backups, hashes, apply / restore)
```

## Data model

Dawn of War IV (Unity 6, IL2CPP) stores its balance data as `MonoBehaviour` objects in
Addressables bundles. Each object is serialized with a type tree, and polymorphic parts use
Unity's `[SerializeReference]`: a registry `references.RefIds` with entries `{rid, type{class, ns,
asm}, data}`, referenced elsewhere as `{rid: …}`.

The **Scanner** (`Core/Scanner.cs`) walks all bundles with AssetsTools.NET and keeps objects whose
name has a known prefix. It converts them to JSON (vectors flattened, references kept as
`{rid}`, NaN as `null`) and stores them in a gzip JSON-lines cache. The cache is rebuilt when the
game's `version.txt` changes. Originals are always read from the backups, so the cache never
contains modded values.

## Linking

The **Linker** (`Core/Linker.cs`) builds the view model:

* unit → models (`md_`) and vehicles (`vehicle_`) with their amounts → weapons (`wpn_`, via
  `WeaponSharedData` references in the model's references),
* unit → veterancy (`vet_`, or `vet_…_skirmish` where it exists – the skirmish game uses that one),
* unit → reinforcement ability (`ExecuteAbilityOrder` → `abi_…_reinforcement…`),
* building → build options (`UnitBuildOptionData`: unit, cost, time), research and upgrade options,
  construction cost (`con_`),
* category per unit: infantry, vehicles, heroes.

**Skirmish overrides:** many values exist twice – the campaign base value and an entry in
`_skirmishOverrides._serializedOverrideEntries` (`Type|OVERRIDE_KEY_X|value`). The editor shows
the effective skirmish value and the base value as a note. Cost overrides are partial arrays: listed
resources replace the base value (`"NaN"` = keep it), unlisted ones keep it.

## Change engine

`Core/ChangeEngine.cs` turns a profile into modified copies of the objects:

* **shortcuts** map friendly names (`health`, `damage`, `squad` …) to paths and override keys,
* **wildcards** select several objects; missing fields are skipped,
* **groups** (`group:<faction|all>:<category>`) expand to concrete targets – models, weapons,
  units, build options, veterancy files, reinforcement abilities,
* relative values are applied to base value and override separately,
* in the UI the engine runs in **lenient** mode: a line that fails is skipped and reported.

The engine never writes files. The UI runs it after every edit and links the result again, so
the preview always shows the values the game will get.

## Veterancy

`Core/VetEffects.cs` handles the structural changes:

* A veterancy bonus is a `LevelBuffs` entry: `{BuffName, BuffComponents: [BuffComponentData,
  <Stat>BuffComponentData], ModifiersPerLevel[n]}`. The stat class (e.g.
  `AllDamageBuffComponentData`) decides what is buffed. Adding a bonus appends an entry and a new
  reference. New `rid`s are derived from object name and class, so repeated applies give identical files.
* More levels lengthen `RequiredExperiencePerLevel` and every `ModifiersPerLevel` list.
* Extra models per level-up add the game's own "More Models" upgrade action
  (`AddDefaultModelToUnitActionConfigData`) to the file's `LevelUpEffects`.

## Writing bundles

`Core/BundleWriter.cs` loads the **original** bundle, walks the object's field tree and the changed
JSON in parallel and copies the values. Structure changes are allowed only where the tool makes
them (veterancy lists and references); anything else must keep its shape. The result is packed
with LZ4 again.

If a bundle does not yet know a reference class (e.g. a damage bonus for a faction whose
veterancy files only contain health bonuses), its type description is copied from another
bundle that has it. A ref type's `ScriptTypeIndex` is its own position in the RefTypes list, and the
MonoBehaviour type lists the ref types it uses in `TypeDependencies`. Both are updated.

## Backups and game updates

`Core/ModManager.cs` copies each bundle to `backup\<game folder>-<id>\` (one folder per game
installation, `<id>` = start of a SHA-256 of the full path) before its first change and records SHA-256
hashes of the original and the written file in `applied.json` (written atomically via a `.tmp` file).
Backups of 1.0.0 (directly in `backup\`) are moved there the first time that game folder is opened.
Safety rules: bundle paths must be relative `.bundle` paths inside the folder; a damaged
`applied.json`, or an old backup without a record, blocks apply and restore (the user repairs the
game files via Steam first), so a modded file can never become the "original"; locked game files
(game running) stop an apply before anything is written. Every apply writes from the
backups. Bundles that are no longer part of the profile are restored. If the game file is neither
the original nor the written file, the game was updated or verified. The new file then becomes
the original.
