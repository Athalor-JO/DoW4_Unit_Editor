"""
DoW4 mod tool
-------------
Applies a plain-text change list to the Dawn of War IV bundles.

    py -3.12 dow4_mod.py find  <text>            search identifiers (e.g. "choppaboy")
    py -3.12 dow4_mod.py show  <identifier>      show the editable values of one object
    py -3.12 dow4_mod.py list                    write lookup.csv (open in Excel)
    py -3.12 dow4_mod.py apply <changes.txt> [more.txt ...]
    py -3.12 dow4_mod.py restore                 put all original bundles back

Settings are read from dow4_mod.ini next to this script (created on first run).
The tool needs dow4_dump.jsonl.gz (made by dow4_dump.py) as its index.

How "apply" works:
  * The first time a bundle is touched, the original is copied to backup\\.
  * Every apply starts from those originals, so running it twice is safe and
    removing a line from your list really removes that change.
  * "restore" copies every original back.

Change list format (one change per line, # starts a comment):

    <target>   <field>   = <value>

  target  : identifier, * and ? allowed  (unit_ork_choppaboy_*)
            or "build <unit identifier>" for cost / build time of a unit
  value   : 15        set
            x1.5      multiply
            +20 / -20 add / subtract
            25%       = 0.25 (for modifiers)

  Shortcut fields
    unit_...   squad, armor, invuln, vision, range, melee_range, upkeep, retreat_speed, retreat_time
    md_...     health, speed
    vehicle_.. health, speed   (vehicles, walkers, heroes on mounts)
    wpn_...    damage, blast, ap, range, cooldown   (weapon_... objects are visuals only)
    vet_...    xp            (all levels; use x0.5 to halve)
               <Buff>/level  e.g. DMG/level = 10%  -> level n gets n*10%
                             buff names: see "show vet_..."
    res_...    cost, time, startlevel
    upg_...    cost, time
    build ...  cost, time
  Costs: "cost" = the main (first) resource. Or name one:
    req, power, waaagh (Orks), dominion (Necrons)
  AdMech:  noosphere_level = 4   (required network level; on research, units, constructions)
  Anything else is taken as a field path, e.g.
    unit_ork_choppaboy_choppa_default   SimulationData._armor = 2
    vet_ork_choppaboy_skirmish          LevelBuffs[0].ModifiersPerLevel[9].RelativeModifier = 1.5
"""
import configparser
import csv
import fnmatch


def match(name, pat):
    return fnmatch.fnmatchcase(name.lower(), pat.lower())

import gzip
import json
import os
import re
import shutil
import copy
import sys
from collections import defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
INI = os.path.join(HERE, "dow4_mod.ini")
DUMP = os.path.join(HERE, "dow4_dump.jsonl.gz")
BACKUP = os.path.join(HERE, "backup")
STATE = os.path.join(BACKUP, "applied.json")
RESOURCES = {"req": 0, "requisition": 0, "power": 1, "waaagh": 3, "noosphere": 4, "dominion": 5}  # noosphere: legacy, see noosphere_level

# field shortcuts: prefix -> name -> (path, skirmish override key or None)
SHORT = {
    "unit_": {
        "squad": ("Models[0].Amount", None),
        "armor": ("SimulationData._armor", "OVERRIDE_KEY_Armor"),
        "invuln": ("SimulationData._invulnerabilitySave", "OVERRIDE_KEY_InvulnerabilitySave"),
        "vision": ("SimulationData.VisionRange", None),
        "range": ("SimulationData._rangedCombatRange", None),
        "melee_range": ("SimulationData.MeleeCombatRange", None),
        "upkeep": ("SimulationData._requisitionUpkeep", None),
        "retreat_time": ("SimulationData._forcedRetreatTime", "OVERRIDE_KEY_RetreatTime"),
        "retreat_speed": ("SimulationData.RetreatSpeed", None),
    },
    "md_": {
        "health": ("SimulationData._maxHealth", "OVERRIDE_KEY_Health"),
        "speed": ("RunSpeed", None),
    },
    "vehicle_": {
        "health": ("SimulationData._maxHealth", "OVERRIDE_KEY_Health"),
        "speed": ("SimulationData.MotionSpeed", None),
    },
    "wpn_": {
        "damage": ("Damage", "OVERRIDE_KEY_Damage"),
        "blast": ("AreaBlastDamage", "OVERRIDE_KEY_BlastDamage"),
        "ap": ("ArmorPenetration", "OVERRIDE_KEY_ArmorPenetration"),
        "range": ("OptimalRange", None),
        "cooldown": ("CooldownDuration", None),
    },
    "res_": {
        "time": ("SimulationData._duration", None),
    },
    "upg_": {
        "time": ("SimulationData._upgradeTime", "OVERRIDE_KEY_UpgradeTime"),
    },
}


def die(msg):
    print("ERROR:", msg)
    sys.exit(1)


# ---------------------------------------------------------------- settings
def settings():
    cp = configparser.ConfigParser()
    if not os.path.exists(INI):
        cp["paths"] = {"game_folder": r"C:\Program Files (x86)\Steam\steamapps\common\Dawn of War IV"}
        with open(INI, "w") as f:
            cp.write(f)
        die(f"Created {INI}\nOpen it, set game_folder to your Dawn of War IV folder, then run again.")
    cp.read(INI)
    gf = cp["paths"]["game_folder"].strip().strip('"')
    if not os.path.isfile(os.path.join(gf, "version.txt")):
        die(f"game_folder in {INI} looks wrong (no version.txt in {gf})")
    return gf


def load_index():
    if not os.path.exists(DUMP):
        die(f"{DUMP} not found. Run dow4_dump.py first (output goes next to it).")
    objs = []
    header = {}
    with gzip.open(DUMP, "rt", encoding="utf-8") as f:
        for line in f:
            x = json.loads(line)
            if x.get("_header"):
                header = x
                continue
            x["bundle"] = x["bundle"].replace("\\", os.sep).replace("/", os.sep)
            objs.append(x)
    return header, objs


def check_version(gf, header):
    cur = open(os.path.join(gf, "version.txt"), encoding="utf-8", errors="replace").read().strip()
    if header.get("game_version") and header["game_version"] != cur:
        die("The game was updated since the dump was made.\n"
            "  1) py -3.12 dow4_mod.py restore   (if mods were applied)\n"
            "  2) re-run dow4_dump.py\n  3) apply again")
    return cur


# ---------------------------------------------------------------- data helpers
TOK = re.compile(r"([^.\[\]]+)|\[(\d+)\]")


def path_tokens(path):
    return [m.group(1) if m.group(1) is not None else int(m.group(2)) for m in TOK.finditer(path)]


def get_path(d, path):
    for t in path_tokens(path):
        d = d[t]
    return d


def set_path(d, path, value):
    toks = path_tokens(path)
    for t in toks[:-1]:
        d = d[t]
    d[toks[-1]] = value


def calc(old, spec):
    spec = spec.strip()
    pct = spec.endswith("%")
    if pct:
        spec = spec[:-1]
    if spec[0] in "xX*":
        new = old * float(spec[1:])
    elif spec[0] in "+-" and not pct:
        new = old + float(spec)
    else:
        new = float(spec) / 100 if pct else float(spec)
    if isinstance(old, bool):
        return bool(new)
    if isinstance(old, int):
        return int(round(new))
    return new


def fix_override(container, key, value, spec=None):
    """Update a skirmish override entry like 'Int|OVERRIDE_KEY_Health|260' if present.
    With spec, relative changes (x1.5, +10) are computed from the override's own value."""
    if not key or not isinstance(container, dict):
        return False
    ov = container.get("_skirmishOverrides", {}).get("_serializedOverrideEntries")
    if not ov:
        return False
    for i, e in enumerate(ov):
        parts = e.split("|", 2)
        if len(parts) == 3 and parts[1] == key:
            typ = parts[0]
            if typ == "ResourceCostArray":
                arr = json.loads(parts[2])
                rtype, amount = value  # (resource type or None for first entry, amount)
                hit = next((a for a in arr if rtype is None or a["TypeOfResource"] == rtype), None)
                if hit is not None:
                    # the game writes "NaN" (string) for "keep base value"
                    old = float(hit["Amount"]) if isinstance(hit["Amount"], str) else hit["Amount"]
                    v = calc(old, spec) if spec else float(amount)
                    hit["Amount"] = "NaN" if v != v else float(round(v))
                ov[i] = f"{typ}|{key}|{json.dumps(arr, separators=(',', ':'))}"
            elif typ == "Int":
                v = calc(float(parts[2]), spec) if spec else value
                ov[i] = f"Int|{key}|{int(round(v))}"
            else:
                v = calc(float(parts[2]), spec) if spec else value
                ov[i] = f"{typ}|{key}|{float(v)}"
            return True
    return False


def overrides_of(container):
    ov = (container or {}).get("_skirmishOverrides", {}).get("_serializedOverrideEntries") or []
    return [e for e in ov if e]


def set_cost(arr, field, spec, okey_container, okey, label, log, src):
    """field: 'cost' (main = first entry) or a resource name"""
    f = field.lower()
    if f == "cost":
        if not arr:
            die(f"{src}: {label} has no cost entries")
        entry, rtype = arr[0], None
    elif f in RESOURCES:
        rtype = RESOURCES[f]
        entry = next((a for a in arr if a["TypeOfResource"] == rtype), None)
        if entry is None:
            entry = {"TypeOfResource": rtype, "Amount": 0.0}
            arr.append(entry)
    else:
        return False
    old = entry["Amount"]
    entry["Amount"] = float(round(calc(old, spec)))
    done = fix_override(okey_container, okey, (entry["TypeOfResource"] if rtype is None else rtype, entry["Amount"]), spec) if okey else False
    rname = next((k for k, v in RESOURCES.items() if v == entry["TypeOfResource"] and k != "requisition"), str(entry["TypeOfResource"]))
    log(f"  {label}: {rname} cost {old} -> {entry['Amount']}" + ("  (+skirmish override)" if done else ""))
    return True


# ---------------------------------------------------------------- change list
class Change:
    def __init__(self, src, target, field, value):
        self.src, self.target, self.field, self.value = src, target, field, value


def parse_changes(files):
    out = []
    for fn in files:
        if not os.path.exists(fn):
            die(f"change list not found: {fn}")
        for no, raw in enumerate(open(fn, encoding="utf-8"), 1):
            line = raw.split("#", 1)[0].strip()
            if not line:
                continue
            if "=" not in line:
                die(f"{fn}:{no}: missing '='  ->  {raw.strip()}")
            left, value = line.rsplit("=", 1)
            parts = left.split()
            if parts[0].lower() == "build":
                if len(parts) != 3:
                    die(f"{fn}:{no}: use  build <unit> cost|power|time = value")
                out.append(Change(f"{os.path.basename(fn)}:{no}", "build:" + parts[1], parts[2], value.strip()))
            else:
                if len(parts) != 2:
                    die(f"{fn}:{no}: use  <target> <field> = value")
                out.append(Change(f"{os.path.basename(fn)}:{no}", parts[0], parts[1], value.strip()))
    return out


def resolve(changes, objs):
    """Return {bundle: {path_id: [ (change, kind) ]}} plus messages."""
    names = sorted({o["name"] for o in objs})
    plan = defaultdict(lambda: defaultdict(list))
    for c in changes:
        if c.target.startswith("build:"):
            unit = c.target[6:]
            hits = 0
            for o in objs:
                if not o["name"].startswith("bdg_"):
                    continue
                for r in o["data"].get("references", {}).get("RefIds", []):
                    if r["type"]["class"] != "UnitBuildOptionData":
                        continue
                    edn = r["data"].get("EditorDisplayName", "")
                    uid = edn.split("|")[-1].strip()
                    if match(uid, unit):
                        plan[o["bundle"]][o["path_id"]].append((c, ("build", r["rid"], uid)))
                        hits += 1
            if not hits:
                key = unit.lower().replace("*", "").replace("?", "").strip("_")
                close = sorted({n for n in names if n.startswith("unit_") and n.endswith("_default")
                                and any(p and p in n for p in key.split("_")[1:])})[:10]
                die(f"{c.src}: no building builds a unit matching '{unit}'"
                    + (f"\n  Did you mean: {', '.join(close)}" if close else ""))
            continue
        matched = [o for o in objs if match(o["name"], c.target)]
        if not matched:
            close = [n for n in names if c.target.replace("*", "").split("_")[-1] in n][:10]
            die(f"{c.src}: nothing matches '{c.target}'." + (f"\n  Did you mean: {', '.join(close)}" if close else ""))
        for o in matched:
            plan[o["bundle"]][o["path_id"]].append((c, ("obj",)))
    return plan


def apply_to(data, name, c, kind, log):
    f = c.field
    if kind[0] == "build":
        rid, uid = kind[1], kind[2]
        ref = next(r for r in data["references"]["RefIds"] if r["rid"] == rid)
        sd = ref["data"]["SimulationData"]
        fl = f.lower()
        if fl == "time":
            old = sd["_buildTime"]
            sd["_buildTime"] = calc(old, c.value)
            fix_override(sd, "OVERRIDE_KEY_Duration", sd["_buildTime"], c.value)
            log(f"  build {uid} (in {name}): time {old} -> {sd['_buildTime']}")
        elif not set_cost(sd["_buildCost"], fl, c.value, sd, "OVERRIDE_KEY_ResourceCost",
                          f"build {uid} (in {name})", log, c.src):
            die(f"{c.src}: build supports time, cost, {', '.join(RESOURCES)}")
        return

    # veterancy special fields
    if name.startswith("vet_"):
        if f.lower() == "xp":
            lv = data["RequiredExperiencePerLevel"]
            old = [x["ExperiencePoints"] for x in lv]
            for x in lv:
                x["ExperiencePoints"] = calc(x["ExperiencePoints"], c.value)
            log(f"  {name}: xp {old} -> {[x['ExperiencePoints'] for x in lv]}")
            return
        if f.lower().endswith("/level"):
            buff = f[:-6]
            lb = next((b for b in data.get("LevelBuffs", []) if b["BuffName"].lower() == buff.lower()), None)
            if lb is None:
                have = [b["BuffName"] for b in data.get("LevelBuffs", [])]
                if any(ch in c.target for ch in "*?"):
                    log(f"  {name}: skipped, has no {buff} buff (has {have})")
                    return
                die(f"{c.src}: {name} has no buff '{buff}'. Available: {have}")
            ms = lb["ModifiersPerLevel"]
            kindm = "RelativeModifier"
            if not any(m["RelativeModifier"] for m in ms) and any(m["AbsoluteModifier"] for m in ms):
                kindm = "AbsoluteModifier"
            step = calc(0.0, c.value) if not c.value.strip()[0] in "xX*" else None
            old = [round(m[kindm], 4) for m in ms]
            for i, m in enumerate(ms):
                m[kindm] = (m[kindm] * float(c.value.strip()[1:])) if step is None else step * (i + 1)
            log(f"  {name}: {lb['BuffName']} per level {old} -> {[round(m[kindm], 4) for m in ms]}")
            return

    if f.lower() == "noosphere_level":
        n = 0
        for r in data.get("references", {}).get("RefIds", []):
            if r["type"]["class"].startswith("HasNoosphereNetworkLevel"):
                sd = r["data"]["SimulationData"]
                old = sd["Level"]
                sd["Level"] = max(0, calc(old, c.value))
                log(f"  {name}: required Noosphere level {old} -> {sd['Level']}")
                n += 1
        if not n:
            if any(ch in c.target for ch in "*?"):
                log(f"  {name}: skipped, no Noosphere requirement")
                return
            die(f"{c.src}: {name} has no Noosphere level requirement")
        return

    if name.startswith("res_") and f.lower() == "startlevel":
        n = 0
        for r in data.get("references", {}).get("RefIds", []):
            if r["type"]["class"] == "RegisterVeterancyStartingLevelData":
                sd = r["data"]["SimulationData"]
                old = sd["StartingLevel"]
                sd["StartingLevel"] = calc(old, c.value)
                log(f"  {name}: starting level {old} -> {sd['StartingLevel']}")
                n += 1
        if not n:
            die(f"{c.src}: {name} does not set a starting level")
        return

    if name.startswith("res_") and (f.lower() == "cost" or f.lower() in RESOURCES):
        sd = data["SimulationData"]
        set_cost(sd["Cost"], f, c.value, None, None, name, log, c.src)
        return
    if name.startswith("upg_") and (f.lower() == "cost" or f.lower() in RESOURCES):
        sd = data["SimulationData"]
        set_cost(sd["_upgradeCost"], f, c.value, sd, "OVERRIDE_KEY_ResourceCost", name, log, c.src)
        return

    path, okey = f, None
    for pre, table in SHORT.items():
        if name.startswith(pre) and f.lower() in table:
            path, okey = table[f.lower()]
            break
    try:
        old = get_path(data, path)
    except (KeyError, IndexError, TypeError):
        if any(ch in c.target for ch in "*?"):
            log(f"  {name}: skipped, has no field '{f}'")
            return
        die(f"{c.src}: {name} has no field '{f}' (path {path}). Try:  dow4_mod.py show {name}")
    if isinstance(old, (dict, list)):
        die(f"{c.src}: '{path}' in {name} is not a single value")
    new = calc(old, c.value)
    if f.lower() == "cost":
        new = type(old)(round(new))
    set_path(data, path, new)
    container = data
    toks = path_tokens(path)
    if len(toks) > 1:
        container = get_path(data, ".".join(str(t) for t in toks[:1]))
    done = fix_override(container, okey, new, c.value) if okey else False
    log(f"  {name}: {path} {old} -> {new}" + ("  (+skirmish override)" if done else ""))
    if not okey:
        left = [e for e in overrides_of(container if isinstance(container, dict) else {})]
        if left:
            log(f"    note: {name} has skirmish overrides {left} - check they don't override this")


# ---------------------------------------------------------------- commands
def cmd_find(objs, text):
    text = text.lower()
    rows = sorted({(o["name"], o["data"].get("<DisplayName>k__BackingField") or o["data"].get("DisplayName") or "")
                   for o in objs if text in o["name"].lower()
                   or text in str(o["data"].get("<DisplayName>k__BackingField") or o["data"].get("DisplayName") or "").lower()})
    for n, d in rows[:200]:
        print(f"  {n:60} {d}")
    print(f"{len(rows)} matches" + (" (first 200 shown)" if len(rows) > 200 else ""))


def flat(x, p="", out=None, depth=0):
    if out is None:
        out = []
    if isinstance(x, dict):
        for k, v in x.items():
            if k in ("m_GameObject", "m_Script", "references", "m_FileID", "m_PathID", "_skirmishOverrides"):
                continue
            flat(v, f"{p}.{k}" if p else k, out, depth + 1)
    elif isinstance(x, list):
        for i, v in enumerate(x[:12]):
            flat(v, f"{p}[{i}]", out, depth + 1)
    elif isinstance(x, (int, float)) and not isinstance(x, bool):
        out.append((p, x))
    return out


def cmd_show(objs, name):
    hits = [o for o in objs if match(o["name"], name)]
    if not hits:
        die(f"nothing matches {name}")
    for o in hits[:3]:
        d = o["data"]
        print(f"== {o['name']}   ({o['bundle']})")
        if o["name"].startswith("vet_"):
            print("  xp per level:", [x["ExperiencePoints"] for x in d.get("RequiredExperiencePerLevel", [])])
            for b in d.get("LevelBuffs", []):
                ms = b["ModifiersPerLevel"]
                vals = [round(m["RelativeModifier"] or m["AbsoluteModifier"] or m["MultiplicativeModifier"], 3) for m in ms]
                print(f"  {b['BuffName']}/level: {vals}")
        for p, v in flat(d):
            print(f"  {p} = {v}")
        for e in overrides_of(d.get("SimulationData")):
            print(f"  [skirmish override] {e}")
        for r in d.get("references", {}).get("RefIds", []):
            if r["type"]["class"] in ("UnitBuildOptionData", "RegisterVeterancyStartingLevelData"):
                print(f"  {r['data'].get('EditorDisplayName', r['type']['class'])}: {json.dumps(r['data'].get('SimulationData'))[:200]}")
    if len(hits) > 3:
        print(f"... and {len(hits) - 3} more")


def cmd_list(objs):
    out = os.path.join(HERE, "lookup.csv")
    builds = {}
    for o in objs:
        if o["name"].startswith("bdg_"):
            for r in o["data"].get("references", {}).get("RefIds", []):
                if r["type"]["class"] == "UnitBuildOptionData":
                    uid = r["data"].get("EditorDisplayName", "").split("|")[-1].strip()
                    sd = r["data"]["SimulationData"]
                    c = sd.get("_buildCost", [])
                    builds[uid] = (o["name"], c[0]["Amount"] if c else "", c[1]["Amount"] if len(c) > 1 else "", sd.get("_buildTime"))
    with open(out, "w", newline="", encoding="utf-8-sig") as f:
        w = csv.writer(f, delimiter=";")
        w.writerow(["identifier", "type", "faction", "editor name", "squad", "armor", "invuln", "health", "damage", "ap",
                    "cost req", "cost power", "time", "built in", "bundle"])
        for o in sorted(objs, key=lambda o: o["name"]):
            n, d = o["name"], o["data"]
            typ = n.split("_")[0]
            if typ not in ("unit", "md", "vet", "res", "upg", "wpn", "weapon", "buff", "abi", "bdg", "skl", "strat"):
                continue
            fac = n.split("_")[1] if "_" in n else ""
            sd = d.get("SimulationData") or {}
            row = [n, typ, fac, d.get("<DisplayName>k__BackingField") or d.get("DisplayName") or "",
                   d["Models"][0]["Amount"] if d.get("Models") else "",
                   sd.get("_armor", ""), sd.get("_invulnerabilitySave", ""), sd.get("_maxHealth", ""),
                   d.get("Damage", ""), d.get("ArmorPenetration", ""), "", "", "", "", o["bundle"]]
            if typ == "res":
                c = sd.get("Cost") or []
                row[10] = c[0]["Amount"] if c else ""
                row[12] = sd.get("_duration", "")
            if typ == "upg":
                c = sd.get("_upgradeCost") or []
                row[10] = c[0]["Amount"] if c else ""
                row[11] = c[1]["Amount"] if len(c) > 1 else ""
                row[12] = sd.get("_upgradeTime", "")
            if n in builds:
                b = builds[n]
                row[10], row[11], row[12], row[13] = b[1], b[2], b[3], b[0]
            w.writerow(row)
    print(f"written: {out}")


def load_state():
    if os.path.exists(STATE):
        return json.load(open(STATE))
    return {"bundles": []}


def cmd_restore(gf):
    st = load_state()
    if not st["bundles"]:
        print("Nothing to restore.")
        return
    for rel in st["bundles"]:
        b = os.path.join(BACKUP, rel)
        if os.path.exists(b):
            shutil.copy2(b, os.path.join(gf, rel))
            print("  restored", rel)
    st["bundles"] = []
    json.dump(st, open(STATE, "w"), indent=1)
    print("All original bundles are back.")


def cmd_apply(gf, objs, files):
    try:
        import UnityPy
    except ImportError:
        die("UnityPy missing:  py -3.12 -m pip install UnityPy")
    changes = parse_changes(files)
    plan = resolve(changes, objs)

    # 0. dry run on the index data: any error stops here, before a file is touched
    byid = {(o["bundle"], o["path_id"]): o for o in objs}
    for rel, per_obj in plan.items():
        if not os.path.isfile(os.path.join(gf, rel)):
            die(f"bundle missing in game folder: {rel}")
        for pid, lst in per_obj.items():
            o = byid[(rel, pid)]
            data = copy.deepcopy(o["data"])
            for c, kind in lst:
                apply_to(data, o["name"], c, kind, lambda *_: None)
    print(f"Change list OK ({len(changes)} lines, {len(plan)} bundles). Writing...\n")

    st = load_state()
    os.makedirs(BACKUP, exist_ok=True)

    # 1. put back bundles from an earlier apply that are no longer in the plan
    for rel in list(st["bundles"]):
        if rel not in plan:
            shutil.copy2(os.path.join(BACKUP, rel), os.path.join(gf, rel))
            st["bundles"].remove(rel)
            print("  restored (no longer modded):", rel)

    log = print
    for rel, per_obj in plan.items():
        game_file = os.path.join(gf, rel)
        bak = os.path.join(BACKUP, rel)
        if not os.path.exists(bak):
            os.makedirs(os.path.dirname(bak), exist_ok=True)
            shutil.copy2(game_file, bak)
        print(f"[{rel}]")
        env = UnityPy.load(bak)  # always start from the original
        for obj in env.objects:
            if obj.path_id not in per_obj:
                continue
            data = obj.read_typetree()
            name = data.get("m_Name", "?")
            for c, kind in per_obj[obj.path_id]:
                apply_to(data, name, c, kind, log)
            obj.save_typetree(data)
        tmp = game_file + ".tmp"
        with open(tmp, "wb") as f:
            f.write(env.file.save(packer="original"))
        os.replace(tmp, game_file)
        if rel not in st["bundles"]:
            st["bundles"].append(rel)
    json.dump(st, open(STATE, "w"), indent=1)
    print(f"\nDone: {len(plan)} bundle(s) modded. Undo with:  py -3.12 dow4_mod.py restore")


def main():
    if len(sys.argv) < 2 or sys.argv[1] not in ("find", "show", "list", "apply", "restore"):
        print(__doc__)
        return
    cmd = sys.argv[1]
    if cmd == "restore":
        cmd_restore(settings())
        return
    header, objs = load_index()
    if cmd == "find":
        cmd_find(objs, " ".join(sys.argv[2:]))
    elif cmd == "show":
        cmd_show(objs, sys.argv[2])
    elif cmd == "list":
        cmd_list(objs)
    elif cmd == "apply":
        gf = settings()
        check_version(gf, header)
        cmd_apply(gf, objs, sys.argv[2:])


if __name__ == "__main__":
    main()
