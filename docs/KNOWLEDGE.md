# DoW4 Modding – Projektwissen

Stand: 01.12.2026 · Spielversion: Unity 6000.3, IL2CPP · Tool-Version 0.5.0 (in Test)

## 1. Ziel und Rahmen

- Jan baut Mods für **Warhammer 40,000: Dawn of War IV**. Es sind private Balance-Mods: Werte von Einheiten, Gebäuden, Forschung, Upgrades und Veteranen.
- Dafür gibt es ein eigenes Tool, den **DoW4 Unit Editor**:
  - C# WinForms, eine Single-File-exe ohne Abhängigkeiten, portabel.
  - Repo: **Athalor-JO/DoW4_Unit_Editor** (privat). Später evtl. für andere Spieler, daher so unintrusiv wie möglich.
- Feste Regeln:
  - `config.dat` und `Lang/*.lang` sind passwortgeschützte ZIPs. **Nicht entschlüsseln**: kein Passwort extrahieren, keine Hooks auf das Entpacken. Objekte im Speicher per BepInEx ansehen ist okay.
  - **Nicht ohne ausdrückliche Zustimmung auf `main` pushen.** Arbeit auf Feature-Branches; Jan merged selbst.
  - Keine Spieldateien und keine daraus abgeleiteten DLLs ins Repo.
- Kommunikation auf Deutsch, Code und Kommentare englisch.

## 2. Orte

| Was | Wo |
|---|---|
| Spielkopie (Arbeitskopie) | `H:\Claude-Space\DawnOfWar4` |
| Echte Steam-Installation | `H:\SteamLibrary\steamapps\common\DawnOfWar4` (darauf zeigt `dow4_mod.ini` der Python-Tools) |
| Modding-Ordner | `H:\Claude-Space\DoW4_Modding\` mit `Tools\`, `Mods\` (Test-Bundles, z. B. `Test02_ChoppaBoyz15`), `Projekt-Wissen\` (Kopie dieser Datei) und `config.dat` (Kopie, verschlüsselt) |
| Python-Tools, Dump, Mod-Liste | `H:\Claude-Space\DoW4_Modding\Tools\` (`dow4_dump.py`, `dow4_mod.py`, `dow4_mod.ini`, `my_mod.txt`, `lookup.csv`, `dow4_dump.jsonl.gz`, `backup\` der Python-Tools) |
| Python | 3.12 (`py -3.12`), UnityPy installiert |
| Repo | github.com/Athalor-JO/DoW4_Unit_Editor |
| Builds | GitHub Actions → Pre-Release `preview-<branch>` |
| Bericht „Ausbau-Optionen“ | claude.ai Doc „DoW4 Unit Editor – Ausbau-Optionen“ |

Branches:
- `main`: Phase 2.
- `phase3-editing`.
- `phase4-faction-edit`: v0.4, fraktionsweite Änderungen.
- **`phase5-vet-effects`**: v0.5, aktuell, CI grün.
- Phase 3 bis 5 sind noch nicht nach main gemerged.

## 3. Spieldaten – wie DoW4 aufgebaut ist

**Bundles und Objekte**
- Daten liegen in `Addressables\Base\*.bundle` (LZ4, nicht verschlüsselt). Es gibt **keine Integritätsprüfung**: geänderte Bundles werden geladen.
- Alle Werte sind MonoBehaviours mit Typbäumen und SerializeReference (`references.RefIds`: rid, type{class, ns, asm}, data).

**Namenspräfixe**

| Präfix | Inhalt |
|---|---|
| `unit_<fac>_*` | Einheiten: Truppgröße, Rüstung, Invuln, Sicht, Reichweite, Unterhalt, Rückzug. `_default` = im Skirmish spielbar, `_base` = Vorlage (ändern bringt nichts!), `_tls` = Last Stand, sonst Kampagne |
| `md_` | Modelle (Infanterie): Leben, RunSpeed |
| `vehicle_` | Fahrzeuge, Läufer, berittene Helden: Leben, MotionSpeed |
| `wpn_` | Waffenwerte: Damage (ggf. DamagePerMinute), ArmorPenetration, AreaBlastDamage, MaxRange, Cooldown. **`weapon_` = nur Visuals** |
| `vet_` | Veteranen. Für ork/nec/adm gibt es `<name>_skirmish`, das im Skirmish genutzt wird (im Spiel bestätigt). SPM hat nur eine Datei |
| `res_` / `upg_` | Forschung / Upgrades: Kosten, Zeit |
| `bdg_` | Gebäude: Leben = `FinishedStructurePhaseData._simulationData._maxHealth`. Baut Einheiten über `UnitBuildOptionData` (Kosten `_buildCost`, Zeit `_buildTime`) |
| `con_` | Baukosten von Gebäuden (`SimulationData._buildCost`, `_previewStructure` → bdg) |
| `buff_`, `abi_`, `strat_`, `skl_` | Buffs, Fähigkeiten, Stratagems, Skills |

- Fraktionen: spm, ork, nec, adm, imp.
- Ressourcen-Typen: 0 req, 1 power, 3 waaagh, 4 noosphere (alt/ungenutzt), 5 dominion.

**Skirmish-Overrides**
- Format: `_skirmishOverrides._serializedOverrideEntries` = Strings `Type|OVERRIDE_KEY_X|value`.
- Keys: Health, Armor, InvulnerabilitySave, RetreatTime, Damage, ArmorPenetration, BlastDamage, MaxRange, UpgradeTime, Duration, ResourceCost, PopulationCost …
- Gespeichert werden Grundwert (Kampagne) und Override (Skirmish). Relative Änderungen werden auf beide **separat** angewendet.
- `ResourceCost`-Override ist ein JSON-Array, das die Kostenliste **patcht**:
  - Gelistete Ressourcen bekommen den Override-Wert.
  - `"Amount":"NaN"` (als String) heißt: Grundwert behalten.
  - **Nicht gelistete Ressourcen behalten den Grundwert.**

**WAAAGH! und Noosphere** (geklärt am 01.12.)
- **WAAAGH!** ist kein verbrauchter Rohstoff. Der Waaagh-Eintrag in der Kostenliste einer Ork-Einheit ist die **Freischaltschwelle**, z. B. Mega Nobz 18, Deff Dread 28, Gunwagon 40, Gorkanaut 70. Im Spiel wird Waaagh nicht als Zahl angezeigt.
- Zusätzlich gibt es `HasResourceConditionData` (Typ 3, Stufen 18/40/70) in Buff-Bedingungen der Ork-Kaserne. Was die genau steuern, ist offen.
- **AdMech Noosphere:** ebenfalls nur Schwelle, aber als eigene Bedingung an der Bauoption: `HasNoosphereNetworkLevelBeenAchievedConditionData.SimulationData.Level`. Wird nicht verbraucht.
- **Necrons:** nur req + power.

**Veteranen**
- `RequiredExperiencePerLevel[]` (XP pro Stufe).
- `LevelBuffs[]` hat diese Struktur: `{BuffName (nur Label), BuffComponents:[{rid}→BuffComponentData, {rid}→<Stat>BuffComponentData], ModifiersPerLevel[10]{AbsoluteModifier, RelativeModifier, MultiplicativeModifier}}`.
- Die Werte gelten **pro Stufe kumulativ als Gesamtwert**: Stufe n hat n × Schritt (z. B. 0.05, 0.10 … 0.50).
- Die Stat-Klasse bestimmt, was gebufft wird. Sie hat keine eigenen Felder. Es gibt 85 Stat-Klassen.
- Vorhandene Stat-Klassen in den Vet-Bundles:

| Fraktion | Klassen |
|---|---|
| SPM | AllDamage, MaxHealth |
| Ork | MaxHealth, ModelCount (alle 0, Platzhalter) |
| Nec / AdM / Imp | nur MaxHealth |

- Normale Buffs nutzen `BuffModifierComponentData` mit `_absoluteModifier` bzw. `_relativeModifier`:
  - AP und Armor absolut (+3, +1).
  - FiringRate relativ (+0.3).

**Weitere Befunde**
- Upgrades für einzelne Einheiten (Wargear) existieren als `upg_`.
- Forschung kann die Veteranen-Startstufe setzen (`RegisterVeterancyStartingLevelData.StartingLevel`).

## 4. Der DoW4 Unit Editor

**Bedienung**
- Spielordner wählen, dann den Scan starten. Der Scan liest die Originale aus den Backups, sonst aus dem Spiel, und erzeugt den Cache `data_cache.jsonl.gz`.
- Danach: Fraktions-Kacheln → Tabs Units / Buildings / Research / Upgrades → Detail-Grid.
- Werte ändern sich per Doppelklick.
- **Apply** schreibt die Bundles neu, **Restore** stellt die Originale wieder her.

**Dateien neben der exe**
- `settings.json`, `data_cache.jsonl.gz`, `profiles\` (+ `_autosave.txt`).
- `backup\` mit Originalen und `applied.json` (SHA256 von Original und geschriebener Datei; erkennt Spiel-Patches).

**Architektur** (`src/DoW4UnitEditor/`)

| Datei | Aufgabe |
|---|---|
| `Core/Scanner.cs` | Liest Bundles mit AssetsTools.NET 3.0 und erzeugt UnityPy-ähnliches JSON |
| `Core/Linker.cs` | Verknüpft alles zu Einheiten → Modelle → Waffen, Veteranen, Baukosten. Rechnet effektive Skirmish-Werte; `EffCost` patcht Kosten |
| `Core/ChangeEngine.cs` | Change-Listen (Text) → geänderte JSON-Objekte; Shortcuts, Wildcards, Gruppen, Dry-Run |
| `Core/VetEffects.cs` | Veteraneneffekte hinzufügen und entfernen |
| `Core/BundleWriter.cs` | Schreibt Werte zurück ins Original-Bundle (parallele Traversierung), packt LZ4 (Fallback unkomprimiert). Strukturänderungen nur für LevelBuffs und Managed References |
| `Core/ModManager.cs` | Backups, Apply/Restore, Patch-Erkennung |
| `Core/CostArray.cs` | Parsen und Schreiben von Kosten-Overrides inkl. „NaN“ |
| `UI/MainForm.cs` | Oberfläche; `UI/EditSpec.cs`; `UI/Dialogs.cs` |

**Change-Listen-Syntax** (Profil, Strg+E)

```
<target> <field> = <value>        # Kommentar
Werte: 15 (setzen)  x1.5  +20 / -20  10% (=0.10)     Wildcards: unit_ork_*_default
unit_: squad armor invuln range melee_range vision upkeep retreat_speed retreat_time
md_/vehicle_: health speed aoc    wpn_: damage blast ap range max_range cooldown
vet_: xp, <BuffName>/level = 10%
res_: cost time startlevel noosphere_level    upg_: cost time    bdg_: health armor   con_: cost
build <unit> cost|req|power|waaagh|dominion|time = …   (Kosten in jedem Gebäude, das sie baut)
group:<fac>:infantry|vehicles|buildings|general <field> = x1.1   (fraktionsweit, alle Varianten relativ)
   infantry/vehicles: health damage armor speed cost time upkeep range
   buildings: health armor cost   general: research_cost research_time xp
Veteraneneffekte (v0.5):
vet_x +DMG/level = 5%          hinzufügen bzw. setzen
vet_x -DMG/level = 0           entfernen
vet_x +ARMOR/level = 0,0,1,1,1,2,2,2,3,3    Liste pro Stufe
group:ork:infantry +DMG/level = 5%           alle Vet-Dateien der Gruppe (inkl. _skirmish)
Effekte: DMG HP ARMOR AP INVULN FIRERATE ACCURACY RANGE VISION SPEED COOLDOWN DMGTAKEN HEALING MODELS
```

**Veteraneneffekte**
- Gehen nach dem Muster vor, das die Spieldateien selbst nutzen.
- Kennt das Bundle die Stat-Klasse noch nicht, kopiert BundleWriter die RefType-Typbeschreibung aus einem Spender-Bundle (`Result.TypeDonors`). Dabei:
  - wird der ScriptTypeIndex umgemappt,
  - werden die TypeDependencies des MonoBehaviour-Typs ergänzt.
- Neue rids sind deterministisch (Hash aus Objektname und Klasse).
- Typen, die schon im Bundle vorhanden sind (z. B. SPM DMG), sind risikoarm.
- **Im Spiel noch ungetestet**, insbesondere die Typ-Kopie.

## 5. Arbeitsweise und Tooling

**CI (GitHub Actions, `windows-latest`)**
- Läuft bei jedem Push auf einen Branch.
- Erzeugt `dotnet publish` als Single-File self-contained und das Pre-Release `preview-<branch>`.
- Logs gehen in die Branches `ci-logs` und `ci-logs-<branch>`. Abruf: `git fetch origin +ci-logs-<branch>:refs/remotes/origin/ci-logs-<branch>` (das `+` ist nötig).

**Lokal**
- In der Cloud-Sandbox ist NuGet gesperrt. Deshalb wird nur der Core gegen den Dump kompiliert und getestet (Test-Harness mit net8.0). Die UI baut ausschließlich das CI.
- **Desktop-App am PC (Projekt-Chat):** Der Ordner `H:\Claude-Space` ist verbunden. Dateien auflisten, in die Cloud holen (kleine Dateien gehen) und zurückschreiben funktioniert. Es gibt aber **kein Terminal auf dem PC**: nichts direkt dort ausführen.
- Für Bauen und Testen auf dem PC selbst: den **Code-Tab der Desktop-App (Claude Code)** mit Ordner `H:\Claude-Space` nutzen.
- Große Bundles in die Cloud zu holen, war unzuverlässig (über ~2,5 MB).

**Python-Tools** (Vorläufer, weiterhin nutzbar)
- `dow4_dump.py` erzeugt den Dump (gz-jsonl).
- `dow4_mod.py` bietet find/show/list/apply/restore mit ähnlicher Syntax, kennt aber **keine** `group:`-Ziele und keine Vet-Effekte.

**Bekannte Fallstricke**
- `_base` ändern bringt nichts; die `_default`-Varianten ändern.
- `weapon_` sind nur Visuals.
- Overrides immer separat skalieren.
- NaN in Kosten-Overrides als `"NaN"`-String erhalten.
- Kosten über den Ressourcennamen adressieren, nicht über den Index.
- Bei Wildcards fehlende Felder überspringen statt abzubrechen.
- Vor dem Schreiben immer einen Dry-Run machen.

## 6. Offene Punkte (siehe `ROADMAP.md` im Repo)

1. **Ingame-Test v0.5**: zuerst ein Effekt mit vorhandenem Typ (DMG für eine SPM-Einheit ohne DMG), dann ein fremder Typ (z. B. `vet_ork_choppaboy_skirmish +DMG/level = 50%`). Klären, welche Effekte wirklich greifen; ARMOR, AP, INVULN und MODELS sind geraten.
2. Waaagh-Schwellen (18/40/70) in den Kasernen-Buffs untersuchen; Schwellen im UI eigens anzeigen und editierbar machen.
3. Steam-Ordner automatisch erkennen; Diff-Ansicht „Was ändert mein Profil?“; Dateigröße nach Apply prüfen; Tests im CI.
4. Phasen 3–5 nach `main` mergen, sobald getestet.
5. Später: BepInEx-Inspektions-Plugin für den Inhalt von `config.dat` (im Speicher), Python-Tool nachziehen.

**Community-Stand**
- Nexus Mods: BepInEx-Pack für DoW4 (gepatchte Cpp2IL) und UW Fix. Laut UW-Fix-Autor kein bekannter Anti-Cheat.
- EULA ist widersprüchlich: §8 erlaubt Mods „subject to Schedule 1“, §9 verbietet das Verändern von Dateien und Reverse Engineering.
