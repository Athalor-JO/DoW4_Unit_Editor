"""
DoW4 data linker (phase 1)
Builds a linked, UI-ready model from the raw dump:

  faction -> units -> squad members (models / vehicles) -> weapons
                   -> veterancy, build options (building, cost, time), wargear upgrades
          -> buildings -> construction cost, health, units / research / upgrades offered
          -> research  -> cost, time, offered by

Every editable value is stored as {"v": effective value, "path": ..., "obj": identifier}
so the UI can show it and the mod writer knows where it lives.
"Effective" = skirmish override if the object has one, else the base value.
"""
import json
import pickle
import re
import sys
from collections import defaultdict

FACTIONS = {"spm": "Space Marines", "ork": "Orks", "nec": "Necrons", "adm": "Adeptus Mechanicus", "imp": "Imperial Guard"}
RES = {0: "req", 1: "power", 3: "waaagh", 4: "noosphere", 5: "dominion"}


def noosphere_level(name, d):
    """AdMech: Noosphere network level required (a condition, not a consumed resource)"""
    for i, r in enumerate(refs(d)):
        if r["type"]["class"].startswith("HasNoosphereNetworkLevel"):
            return {"v": r["data"]["SimulationData"].get("Level"), "obj": name, "path": f"references.RefIds[{i}].data.SimulationData.Level"}
    return None



def load(path):
    if path.endswith(".pkl"):
        return pickle.load(open(path, "rb"))
    import gzip
    out = []
    for line in gzip.open(path, "rt", encoding="utf-8"):
        x = json.loads(line)
        if not x.get("_header"):
            out.append(x)
    return out


class Model:
    def __init__(self, objs):
        self.by_name = {}
        self.by_pid = {}
        for o in objs:
            self.by_name.setdefault(o["name"], o)
            self.by_pid.setdefault(o["path_id"], o)

    def name_of(self, ref):
        if isinstance(ref, dict) and ref.get("m_PathID"):
            o = self.by_pid.get(ref["m_PathID"])
            return o["name"] if o else None
        return None

    def data(self, name):
        o = self.by_name.get(name)
        return o["data"] if o else None


def overrides(sd):
    out = {}
    if not isinstance(sd, dict):
        return out
    for e in (sd.get("_skirmishOverrides") or {}).get("_serializedOverrideEntries") or []:
        p = e.split("|", 2)
        if len(p) == 3:
            out[p[1]] = (p[0], p[2])
    return out


def eff(sd, field, okey, obj, path):
    """value with skirmish override applied"""
    base = sd.get(field) if isinstance(sd, dict) else None
    ov = overrides(sd).get(okey) if okey else None
    v = base
    if ov:
        t, raw = ov
        if t == "Int":
            v = int(raw)
        elif t == "Float":
            v = float(raw)
        elif t == "ResourceCostArray":
            v = json.loads(raw)
    rec = {"v": v, "obj": obj, "path": path}
    if ov and v != base:
        rec["base"] = base
    return rec


def costs(arr):
    d = {}
    for c in arr or []:
        d[RES.get(c["TypeOfResource"], f"res{c['TypeOfResource']}")] = c["Amount"]
    return d


def refs(data):
    return (data.get("references") or {}).get("RefIds") or []


def link(objs):
    M = Model(objs)
    out = {f: {"name": n, "units": {}, "buildings": {}, "research": {}, "upgrades": {}} for f, n in FACTIONS.items()}

    def fac(name):
        p = name.split("_")
        return p[1] if len(p) > 1 and p[1] in FACTIONS else None

    # ---- weapons
    def weapon(name):
        d = M.data(name)
        if not d:
            return None
        return {
            "id": name,
            "damage": eff(d, "Damage", "OVERRIDE_KEY_Damage", name, "Damage"),
            "ap": eff(d, "ArmorPenetration", "OVERRIDE_KEY_ArmorPenetration", name, "ArmorPenetration"),
            "per_minute": bool(d.get("DamagePerMinute")),
            "blast": eff(d, "AreaBlastDamage", "OVERRIDE_KEY_BlastDamage", name, "AreaBlastDamage"),
            "blast_radius": d.get("AreaDamageRadius"),
            "max_range": eff(d, "MaxRange", "OVERRIDE_KEY_MaxRange", name, "MaxRange"),
            "cooldown": {"v": d.get("CooldownDuration"), "obj": name, "path": "CooldownDuration"},
            "melee": d.get("Type") == 1,
        }

    def weapons_of(d):
        ws = []
        for r in refs(d):
            n = M.name_of(r["data"].get("WeaponSharedData")) if isinstance(r["data"], dict) else None
            if n and n.startswith("wpn_") and n not in [w["id"] for w in ws]:
                w = weapon(n)
                if w:
                    ws.append(w)
        return ws

    # ---- squad members
    def member(name, amount, kind):
        d = M.data(name)
        if not d:
            return {"id": name, "amount": amount, "missing": True}
        sd = d.get("SimulationData") or {}
        m = {"id": name, "kind": kind, "amount": amount,
             "health": eff(sd, "_maxHealth", "OVERRIDE_KEY_Health", name, "SimulationData._maxHealth"),
             "weapons": weapons_of(d)}
        if kind == "model":
            m["speed"] = {"v": d.get("RunSpeed"), "obj": name, "path": "RunSpeed"}
            if sd.get("_armourOfContempt"):
                m["armour_of_contempt"] = eff(sd, "_armourOfContempt", "OVERRIDE_KEY_ArmourOfContempt", name,
                                              "SimulationData._armourOfContempt")
        else:
            m["speed"] = {"v": sd.get("MotionSpeed"), "obj": name, "path": "SimulationData.MotionSpeed"}
        return m

    # ---- upgrades
    def upgrade(name):
        d = M.data(name)
        if not d:
            return None
        sd = d.get("SimulationData") or {}
        c = eff(sd, "_upgradeCost", "OVERRIDE_KEY_ResourceCost", name, "SimulationData._upgradeCost")
        c["v"] = costs(c["v"])
        if "base" in c:
            c["base"] = costs(c["base"])
        effects = sorted({r["type"]["class"].replace("ActionConfigData", "") for r in refs(d)
                          if r["type"]["class"].endswith("ActionConfigData")})
        return {"id": name, "name": d.get("DisplayName", ""), "slot": sd.get("SlotTag"),
                "cost": c, "time": eff(sd, "_upgradeTime", "OVERRIDE_KEY_UpgradeTime", name, "SimulationData._upgradeTime"),
                "effects": effects}

    # ---- veterancy
    def veterancy(name):
        d = M.data(name)
        if not d:
            return None
        buffs = {}
        for i, b in enumerate(d.get("LevelBuffs") or []):
            vals = [m["RelativeModifier"] or m["AbsoluteModifier"] or m["MultiplicativeModifier"] for m in b["ModifiersPerLevel"]]
            if any(vals):
                buffs[b["BuffName"]] = {"per_level": [round(v, 4) for v in vals], "obj": name, "path": f"LevelBuffs[{i}]"}
        return {"id": name, "xp": [x["ExperiencePoints"] for x in d.get("RequiredExperiencePerLevel") or []], "buffs": buffs}

    # ---- buildings (scan first: who builds / researches / upgrades what)
    built_by = defaultdict(list)
    researched_at = defaultdict(list)
    construction = {}
    for o in objs:
        n = o["name"]
        if n.startswith("con_") and fac(n):
            sd = o["data"].get("SimulationData") or {}
            target = M.name_of(o["data"].get("_previewStructure"))
            c = eff(sd, "_buildCost", "OVERRIDE_KEY_ResourceCost", n, "SimulationData._buildCost")
            c["v"] = costs(c["v"])
            if "base" in c:
                c["base"] = costs(c["base"])
            if target:
                construction[target] = c
    for o in objs:
        n, d = o["name"], o["data"]
        f = fac(n)
        if not n.startswith("bdg_") or not f or not isinstance(d.get("SimulationData"), dict) or "StructurePhases" not in d:
            continue
        b = {"id": n, "name": d.get("<DisplayName>k__BackingField", ""), "units": [], "research": [], "upgrades": [],
             "cost": construction.get(n)}
        for r in refs(d):
            cls, rd = r["type"]["class"], r["data"]
            if cls == "FinishedStructurePhaseData":
                sd = rd.get("_simulationData") or {}
                idx = refs(d).index(r)
                b["health"] = eff(sd, "_maxHealth", "OVERRIDE_KEY_Health", n,
                                  f"references.RefIds[{idx}].data._simulationData._maxHealth")
                b["armor"] = sd.get("_armor")
            elif cls == "UnitBuildOptionData":
                u = M.name_of(rd.get("Unit"))
                sd = rd["SimulationData"]
                c = eff(sd, "_buildCost", "OVERRIDE_KEY_ResourceCost", n, f"build:{u}")
                c["v"] = costs(c["v"])
                if "base" in c:
                    c["base"] = costs(c["base"])
                t = eff(sd, "_buildTime", "OVERRIDE_KEY_Duration", n, f"build:{u}")
                b["units"].append(u)
                built_by[u].append({"building": n, "cost": c, "time": t})
            elif cls == "ResearchOptionData":
                rn = M.name_of(rd.get("Research"))
                if rn:
                    b["research"].append(rn)
                    researched_at[rn].append(n)
            elif cls == "SlotUpgradeOptionData":
                un = M.name_of(rd.get("Upgrade"))
                if un:
                    b["upgrades"].append(un)
        out[f]["buildings"][n] = b

    # ---- units
    for o in objs:
        n, d = o["name"], o["data"]
        f = fac(n)
        if not n.startswith("unit_") or not f or not isinstance(d.get("SimulationData"), dict):
            continue
        sd = d["SimulationData"]
        variant = n.rsplit("_", 1)[-1]
        u = {
            "id": n, "name": d.get("<DisplayName>k__BackingField", ""),
            "playable": n.endswith("_default"), "variant": variant,
            "base": d.get("BaseUnitIdentifier"),
            "armor": eff(sd, "_armor", "OVERRIDE_KEY_Armor", n, "SimulationData._armor"),
            "invuln": eff(sd, "_invulnerabilitySave", "OVERRIDE_KEY_InvulnerabilitySave", n, "SimulationData._invulnerabilitySave"),
            "vision": {"v": sd.get("VisionRange"), "obj": n, "path": "SimulationData.VisionRange"},
            "range": {"v": sd.get("_rangedCombatRange"), "obj": n, "path": "SimulationData._rangedCombatRange"},
            "upkeep": {"v": sd.get("_requisitionUpkeep"), "obj": n, "path": "SimulationData._requisitionUpkeep"},
            "retreat_time": eff(sd, "_forcedRetreatTime", "OVERRIDE_KEY_RetreatTime", n, "SimulationData._forcedRetreatTime"),
            "squad": [], "veterancy": None, "build": built_by.get(n, []), "wargear": [],
            "noosphere_level": noosphere_level(n, d),
        }
        for i, m in enumerate(d.get("Models") or []):
            mn = M.name_of(m.get("Model"))
            mem = member(mn, m["Amount"], "model") if mn else {"id": None, "amount": m["Amount"], "missing": True}
            mem["amount_ref"] = {"obj": n, "path": f"Models[{i}].Amount"}
            u["squad"].append(mem)
        for i, v in enumerate(d.get("Vehicles") or []):
            vn = M.name_of(v.get("Vehicle"))
            mem = member(vn, v["Amount"], "vehicle") if vn else {"id": None, "amount": v["Amount"], "missing": True}
            mem["amount_ref"] = {"obj": n, "path": f"Vehicles[{i}].Amount"}
            u["squad"].append(mem)
        vn = M.name_of(d.get("VeterancyData"))
        if vn:
            u["veterancy"] = veterancy(vn)
            # units link the campaign file; where a "<name>_skirmish" twin exists, skirmish uses
            # that one (confirmed in game). Space Marines have no twins -> one file for both.
            if M.data(vn + "_skirmish"):
                u["veterancy_campaign"] = u["veterancy"]
                u["veterancy"] = veterancy(vn + "_skirmish")
        seen = set()
        for r in refs(d):
            rd = r["data"] if isinstance(r["data"], dict) else {}
            for key in ("Upgrade", "PreInstalledUpgradeData"):
                un = M.name_of(rd.get(key))
                if un and un.startswith("upg_") and un not in seen:
                    seen.add(un)
                    up = upgrade(un)
                    if up:
                        up["preinstalled"] = key == "PreInstalledUpgradeData"
                        u["wargear"].append(up)
        out[f]["units"][n] = u

    # ---- research and building upgrades
    for o in objs:
        n, d = o["name"], o["data"]
        f = fac(n)
        if not f:
            continue
        if n.startswith("res_"):
            sd = d.get("SimulationData") or {}
            effects = sorted({r["type"]["class"].replace("ActionConfigData", "").replace("Data", "") for r in refs(d)
                              if r["type"]["class"] not in ("ConditionDataList", "ActionDataList") and "Condition" not in r["type"]["class"]})
            out[f]["research"][n] = {"id": n, "name": d.get("DisplayName", ""), "cost": {"v": costs(sd.get("Cost")), "obj": n, "path": "SimulationData.Cost"},
                                     "time": {"v": sd.get("_duration"), "obj": n, "path": "SimulationData._duration"},
                                     "requires": sd.get("DependsOnResearch") or None,
                                     "offered_by": researched_at.get(n, []), "effects": effects,
                                     "noosphere_level": noosphere_level(n, d)}
        elif n.startswith("upg_"):
            up = upgrade(n)
            if up:
                up["offered_by"] = [b for b, bd in out[f]["buildings"].items() if n in bd["upgrades"]]
                out[f]["upgrades"][n] = up
    return out


def report(L):
    for f, F in L.items():
        units = F["units"]
        play = [u for u in units.values() if u["playable"]]
        miss_m = sum(1 for u in play for m in u["squad"] if m.get("missing"))
        no_w = [u["id"] for u in play if not any(m.get("weapons") for m in u["squad"])]
        no_b = [u["id"] for u in play if not u["build"]]
        no_v = [u["id"] for u in play if not u["veterancy"]]
        res_nob = [r for r, x in F["research"].items() if not x["offered_by"]]
        print(f"{F['name']:20} units {len(units):3} (playable {len(play):2}) | buildings {len(F['buildings']):3} | "
              f"research {len(F['research']):3} | upgrades {len(F['upgrades']):3}")
        print(f"    playable: squad members unresolved {miss_m}, no weapons {len(no_w)}, not built anywhere {len(no_b)}, no veterancy {len(no_v)}")
        if no_w: print("      no weapons:", no_w)
        if no_b: print("      not built:", no_b)
        print(f"    research not offered by any building: {len(res_nob)}")


if __name__ == "__main__":
    src = sys.argv[1]
    L = link(load(src))
    json.dump(L, open(sys.argv[2], "w"), indent=1, default=str)
    report(L)
