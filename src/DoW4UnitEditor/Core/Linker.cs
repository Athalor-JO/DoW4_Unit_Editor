using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Builds the linked, UI-ready model from raw objects (C# port of tools/dow4_link.py):
///   faction -> units -> squad members (models / vehicles) -> weapons
///                    -> veterancy (skirmish file where one exists), build options, wargear
///           -> buildings, research, upgrades
/// Values are "effective" = skirmish override if present, else base.
/// </summary>
public static class Linker
{
    public static readonly (string Key, string Name)[] FactionList =
    {
        ("spm", "Space Marines"), ("ork", "Orks"), ("nec", "Necrons"),
        ("adm", "Adeptus Mechanicus"), ("imp", "Imperial Guard"),
    };

    sealed class Index
    {
        public readonly Dictionary<string, RawObject> ByName = new();
        public readonly Dictionary<long, RawObject> ByPid = new();
        public Index(IEnumerable<RawObject> objs)
        {
            foreach (var o in objs)
            {
                ByName.TryAdd(o.Name, o);
                ByPid.TryAdd(o.PathId, o);
            }
        }
        public JsonObject Data(string name) => name != null && ByName.TryGetValue(name, out var o) ? o.Data : null;
        public string NameOf(JsonNode reference)
        {
            if (reference is not JsonObject r) return null;
            var pid = J.Long(r["m_PathID"]);
            if (pid == null || pid == 0) return null;
            return ByPid.TryGetValue(pid.Value, out var o) ? o.Name : null;
        }
    }

    public static Dictionary<string, Faction> Link(List<RawObject> objs)
    {
        var M = new Index(objs);
        var outp = FactionList.ToDictionary(f => f.Key, f => new Faction { Key = f.Key, Name = f.Name });

        string Fac(string name)
        {
            var p = name.Split('_');
            return p.Length > 1 && outp.ContainsKey(p[1]) ? p[1] : null;
        }

        // ---------------- helpers bound to the index
        Weapon MakeWeapon(string name)
        {
            var d = M.Data(name);
            if (d == null) return null;
            return new Weapon
            {
                Id = name,
                Damage = Eff(d, "Damage", "OVERRIDE_KEY_Damage", name, "Damage"),
                Ap = Eff(d, "ArmorPenetration", "OVERRIDE_KEY_ArmorPenetration", name, "ArmorPenetration"),
                Blast = Eff(d, "AreaBlastDamage", "OVERRIDE_KEY_BlastDamage", name, "AreaBlastDamage"),
                BlastRadius = J.Num(d["AreaDamageRadius"]),
                MaxRange = Eff(d, "MaxRange", "OVERRIDE_KEY_MaxRange", name, "MaxRange"),
                Cooldown = Plain(d, "CooldownDuration", name, "CooldownDuration"),
                PerMinute = (J.Num(d["DamagePerMinute"]) ?? 0) != 0,
                Melee = J.Num(d["Type"]) == 1,
            };
        }

        List<Weapon> WeaponsOf(JsonObject d)
        {
            var ws = new List<Weapon>();
            foreach (var r in Refs(d))
            {
                var n = M.NameOf((r["data"] as JsonObject)?["WeaponSharedData"]);
                if (n != null && n.StartsWith("wpn_") && ws.All(w => w.Id != n))
                {
                    var w = MakeWeapon(n);
                    if (w != null) ws.Add(w);
                }
            }
            return ws;
        }

        Member MakeMember(string name, int amount, string kind)
        {
            var d = M.Data(name);
            if (d == null) return new Member { Id = name, Amount = amount, Missing = true };
            var sd = d["SimulationData"] as JsonObject ?? new JsonObject();
            var m = new Member
            {
                Id = name, Kind = kind, Amount = amount,
                Health = Eff(sd, "_maxHealth", "OVERRIDE_KEY_Health", name, "SimulationData._maxHealth"),
                Weapons = WeaponsOf(d),
            };
            if (kind == "model")
            {
                m.Speed = Plain(d, "RunSpeed", name, "RunSpeed");
                if ((J.Num(sd["_armourOfContempt"]) ?? 0) != 0)
                    m.ArmourOfContempt = Eff(sd, "_armourOfContempt", "OVERRIDE_KEY_ArmourOfContempt", name, "SimulationData._armourOfContempt");
            }
            else m.Speed = Plain(sd, "MotionSpeed", name, "SimulationData.MotionSpeed");
            return m;
        }

        Upgrade MakeUpgrade(string name)
        {
            var d = M.Data(name);
            if (d == null) return null;
            var sd = d["SimulationData"] as JsonObject ?? new JsonObject();
            return new Upgrade
            {
                Id = name, Name = J.Str(d["DisplayName"]), Slot = J.Str(sd["SlotTag"]),
                Cost = EffCost(sd, "_upgradeCost", name, "SimulationData._upgradeCost"),
                Time = Eff(sd, "_upgradeTime", "OVERRIDE_KEY_UpgradeTime", name, "SimulationData._upgradeTime"),
                Effects = Refs(d).Select(ClassOf).Where(c => c.EndsWith("ActionConfigData"))
                                 .Select(c => c.Replace("ActionConfigData", "")).Distinct().OrderBy(c => c).ToList(),
            };
        }

        Veterancy MakeVet(string name)
        {
            var d = M.Data(name);
            if (d == null) return null;
            var v = new Veterancy { Id = name };
            foreach (var x in J.Arr(d["RequiredExperiencePerLevel"]))
                v.Xp.Add((int)(J.Num(x?["ExperiencePoints"]) ?? 0));
            var cls = Refs(d).ToDictionary(r => J.Long(r["rid"]) ?? 0, ClassOf);
            int i = 0;
            foreach (var b in J.Arr(d["LevelBuffs"]))
            {
                var ms = J.Arr(b?["ModifiersPerLevel"]).ToList();
                bool rel = ms.Any(m => NZ(J.Num(m?["RelativeModifier"])) != null);
                bool abs = !rel && ms.Any(m => NZ(J.Num(m?["AbsoluteModifier"])) != null);
                var vals = ms.Select(m =>
                    NZ(J.Num(m?["RelativeModifier"])) ?? NZ(J.Num(m?["AbsoluteModifier"])) ?? NZ(J.Num(m?["MultiplicativeModifier"])) ?? 0).ToList();
                var stat = J.Arr(b?["BuffComponents"]).Select(c => cls.GetValueOrDefault(J.Long(c?["rid"]) ?? 0, ""))
                    .FirstOrDefault(c => c.EndsWith("BuffComponentData") && c != "BuffComponentData") ?? "";
                if (vals.Any(x => x != 0))
                    v.Buffs.Add(new VetBuff { Name = J.Str(b?["BuffName"]), PerLevel = vals.Select(x => Math.Round(x, 4)).ToList(), Obj = name, Path = $"LevelBuffs[{i}]", Class = stat, Absolute = abs });
                i++;
            }
            return v;
        }

        // ---------------- buildings: who builds / researches / upgrades what
        var builtBy = new Dictionary<string, List<BuildOption>>();
        var researchedAt = new Dictionary<string, List<string>>();
        var construction = new Dictionary<string, CostVal>();

        foreach (var o in objs)
        {
            if (!o.Name.StartsWith("con_") || Fac(o.Name) == null) continue;
            var sd = o.Data["SimulationData"] as JsonObject;
            var target = M.NameOf(o.Data["_previewStructure"]);
            if (sd != null && target != null)
                construction[target] = EffCost(sd, "_buildCost", o.Name, "SimulationData._buildCost");
        }

        foreach (var o in objs)
        {
            var n = o.Name; var d = o.Data; var f = Fac(n);
            if (!n.StartsWith("bdg_") || f == null || d["SimulationData"] is not JsonObject || !d.ContainsKey("StructurePhases")) continue;
            var b = new Building { Id = n, Name = J.Str(d["<DisplayName>k__BackingField"]), Cost = construction.GetValueOrDefault(n) };
            var refs = Refs(d);
            for (int idx = 0; idx < refs.Count; idx++)
            {
                var r = refs[idx]; var cls = ClassOf(r); var rd = r["data"] as JsonObject;
                if (rd == null) continue;
                switch (cls)
                {
                    case "FinishedStructurePhaseData":
                        var psd = rd["_simulationData"] as JsonObject ?? new JsonObject();
                        b.Health = Eff(psd, "_maxHealth", "OVERRIDE_KEY_Health", n, $"references.RefIds[{idx}].data._simulationData._maxHealth");
                        b.Armor = J.Num(psd["_armor"]);
                        break;
                    case "UnitBuildOptionData":
                        var u = M.NameOf(rd["Unit"]);
                        var usd = rd["SimulationData"] as JsonObject ?? new JsonObject();
                        if (u == null) break;
                        b.Units.Add(u);
                        if (!builtBy.TryGetValue(u, out var lst)) builtBy[u] = lst = new List<BuildOption>();
                        lst.Add(new BuildOption
                        {
                            Building = n,
                            Cost = EffCost(usd, "_buildCost", n, "build:" + u),
                            Time = Eff(usd, "_buildTime", "OVERRIDE_KEY_Duration", n, "build:" + u),
                        });
                        break;
                    case "ResearchOptionData":
                        var rn = M.NameOf(rd["Research"]);
                        if (rn == null) break;
                        b.Research.Add(rn);
                        if (!researchedAt.TryGetValue(rn, out var rl)) researchedAt[rn] = rl = new List<string>();
                        rl.Add(n);
                        break;
                    case "SlotUpgradeOptionData":
                        var un = M.NameOf(rd["Upgrade"]);
                        if (un != null) b.Upgrades.Add(un);
                        break;
                }
            }
            outp[f].Buildings[n] = b;
        }

        // ---------------- units
        foreach (var o in objs)
        {
            var n = o.Name; var d = o.Data; var f = Fac(n);
            if (!n.StartsWith("unit_") || f == null || d["SimulationData"] is not JsonObject sd) continue;
            var u = new Unit
            {
                Id = n, Name = J.Str(d["<DisplayName>k__BackingField"]),
                Playable = n.EndsWith("_default"), Variant = n[(n.LastIndexOf('_') + 1)..],
                BaseUnit = J.Str(d["BaseUnitIdentifier"]),
                Armor = Eff(sd, "_armor", "OVERRIDE_KEY_Armor", n, "SimulationData._armor"),
                Invuln = Eff(sd, "_invulnerabilitySave", "OVERRIDE_KEY_InvulnerabilitySave", n, "SimulationData._invulnerabilitySave"),
                Vision = Plain(sd, "VisionRange", n, "SimulationData.VisionRange"),
                Range = Plain(sd, "_rangedCombatRange", n, "SimulationData._rangedCombatRange"),
                Upkeep = Plain(sd, "_requisitionUpkeep", n, "SimulationData._requisitionUpkeep"),
                RetreatTime = Eff(sd, "_forcedRetreatTime", "OVERRIDE_KEY_RetreatTime", n, "SimulationData._forcedRetreatTime"),
                Build = builtBy.GetValueOrDefault(n) ?? new List<BuildOption>(),
                NoosphereLevel = NoosphereLevel(n, d),
            };
            int i = 0;
            foreach (var m in J.Arr(d["Models"]))
            {
                var mn = M.NameOf(m?["Model"]);
                int amount = (int)(J.Num(m?["Amount"]) ?? 0);
                var mem = mn != null ? MakeMember(mn, amount, "model") : new Member { Amount = amount, Missing = true };
                mem.AmountObj = n; mem.AmountPath = $"Models[{i++}].Amount";
                u.Squad.Add(mem);
            }
            i = 0;
            foreach (var v in J.Arr(d["Vehicles"]))
            {
                var vn = M.NameOf(v?["Vehicle"]);
                int amount = (int)(J.Num(v?["Amount"]) ?? 0);
                var mem = vn != null ? MakeMember(vn, amount, "vehicle") : new Member { Amount = amount, Missing = true };
                mem.AmountObj = n; mem.AmountPath = $"Vehicles[{i++}].Amount";
                u.Squad.Add(mem);
            }
            foreach (var r in Refs(d).Where(r => ClassOf(r) == "ExecuteAbilityOrder"))
            {
                var an = M.NameOf(r["data"]?["Ability"]);
                var ad = an != null && an.Contains("reinforcement") ? M.Data(an) : null;
                if (ad == null) continue;
                u.ReinforceAbility = an;
                var asd = ad["SimulationData"] as JsonObject;
                if (J.Num(ad["SpawnInterval"]) is double si && si > 0) u.ReinforceInterval = new Val { V = si, Obj = an, Path = "SpawnInterval" };
                if (asd != null)
                {
                    u.ReinforceCost = Plain(asd, "CostPercent", an, "SimulationData.CostPercent");
                    u.ReinforceAid = Plain(asd, "AidAmount", an, "SimulationData.AidAmount");
                }
                break;
            }
            u.Category = ChangeEngine.IsHeroName(n) || (u.ReinforceAbility?.Contains("hero_reinforcement") ?? false) ? "heroes"
                       : J.Arr(d["Vehicles"]).Any() ? "vehicles" : "infantry";
            var vet = M.NameOf(d["VeterancyData"]);
            if (vet != null)
            {
                // units link the campaign file; where "<name>_skirmish" exists, skirmish uses it (confirmed in game)
                u.Veterancy = MakeVet(vet);
                if (M.Data(vet + "_skirmish") != null)
                {
                    u.VeterancyCampaign = u.Veterancy;
                    u.Veterancy = MakeVet(vet + "_skirmish");
                }
            }
            var seen = new HashSet<string>();
            foreach (var r in Refs(d))
            {
                if (r["data"] is not JsonObject rd) continue;
                foreach (var key in new[] { "Upgrade", "PreInstalledUpgradeData" })
                {
                    var un = M.NameOf(rd[key]);
                    if (un == null || !un.StartsWith("upg_") || !seen.Add(un)) continue;
                    var up = MakeUpgrade(un);
                    if (up == null) continue;
                    up.Preinstalled = key == "PreInstalledUpgradeData";
                    u.Wargear.Add(up);
                }
            }
            outp[f].Units[n] = u;
        }

        // ---------------- research and building upgrades
        foreach (var o in objs)
        {
            var n = o.Name; var d = o.Data; var f = Fac(n);
            if (f == null) continue;
            if (n.StartsWith("res_"))
            {
                var sd = d["SimulationData"] as JsonObject ?? new JsonObject();
                outp[f].Research[n] = new Research
                {
                    Id = n, Name = J.Str(d["DisplayName"]),
                    Cost = new CostVal { V = Costs(sd["Cost"]), Obj = n, Path = "SimulationData.Cost" },
                    Time = Plain(sd, "_duration", n, "SimulationData._duration"),
                    Requires = string.IsNullOrEmpty(J.Str(sd["DependsOnResearch"])) ? null : J.Str(sd["DependsOnResearch"]),
                    OfferedBy = researchedAt.GetValueOrDefault(n) ?? new List<string>(),
                    Effects = Refs(d).Select(ClassOf)
                        .Where(c => c != "ConditionDataList" && c != "ActionDataList" && !c.Contains("Condition"))
                        .Select(c => c.Replace("ActionConfigData", "").Replace("Data", "")).Distinct().OrderBy(c => c).ToList(),
                    NoosphereLevel = NoosphereLevel(n, d),
                };
            }
            else if (n.StartsWith("upg_"))
            {
                var up = MakeUpgrade(n);
                if (up == null) continue;
                up.OfferedBy = outp[f].Buildings.Where(kv => kv.Value.Upgrades.Contains(n)).Select(kv => kv.Key).ToList();
                outp[f].Upgrades[n] = up;
            }
        }
        return outp;
    }

    // ---------------- value helpers
    static double? NZ(double? x) => x is double v && v != 0 ? v : null;

    public static List<JsonObject> Refs(JsonObject d) =>
        J.Arr((d["references"] as JsonObject)?["RefIds"]).OfType<JsonObject>().ToList();

    public static string ClassOf(JsonObject r) => J.Str((r["type"] as JsonObject)?["class"]) ?? "";

    public static Dictionary<string, (string Type, string Raw)> Overrides(JsonObject sd)
    {
        var res = new Dictionary<string, (string, string)>();
        var entries = (sd?["_skirmishOverrides"] as JsonObject)?["_serializedOverrideEntries"];
        foreach (var e in J.Arr(entries))
        {
            var s = J.Str(e);
            if (string.IsNullOrEmpty(s)) continue;
            var p = s.Split('|', 3);
            if (p.Length == 3) res[p[1]] = (p[0], p[2]);
        }
        return res;
    }

    static Val Plain(JsonObject sd, string field, string obj, string path) =>
        new() { V = J.Num(sd?[field]), Obj = obj, Path = path };

    static Val Eff(JsonObject sd, string field, string okey, string obj, string path)
    {
        var baseV = J.Num(sd?[field]);
        var val = new Val { V = baseV, Obj = obj, Path = path };
        if (okey != null && Overrides(sd).TryGetValue(okey, out var ov) && (ov.Type == "Int" || ov.Type == "Float")
            && double.TryParse(ov.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var x))
        {
            val.V = x;
            if (x != baseV) val.Base = baseV;
        }
        return val;
    }

    static CostVal EffCost(JsonObject sd, string field, string obj, string path)
    {
        var c = new CostVal { V = Costs(sd?[field]), Obj = obj, Path = path };
        if (Overrides(sd).TryGetValue("OVERRIDE_KEY_ResourceCost", out var ov) && ov.Type == "ResourceCostArray")
        {
            try
            {
                // the override patches the cost list: listed resources use the override value
                // ("NaN" = keep the base value), resources it does not list keep their base value.
                // WAAAGH! entries are unlock thresholds (needed, not spent) and are usually not listed.
                var merged = new Dictionary<string, double>(c.V);
                foreach (var (t, a) in CostArray.Parse(ov.Raw))
                    if (!double.IsNaN(a)) merged[Res.Key(t)] = a;
                c.Base = c.V;
                c.V = merged;
            }
            catch (JsonException) { }
        }
        return c;
    }

    public static Dictionary<string, double> Costs(JsonNode arr)
    {
        var d = new Dictionary<string, double>();
        foreach (var c in J.Arr(arr))
        {
            var t = J.Num(c?["TypeOfResource"]);
            var a = J.Num(c?["Amount"]);
            if (t == null) continue;
            d[Res.Key((int)t.Value)] = a ?? double.NaN;
        }
        return d;
    }

    static Val NoosphereLevel(string name, JsonObject d)
    {
        var refs = Refs(d);
        for (int i = 0; i < refs.Count; i++)
            if (ClassOf(refs[i]).StartsWith("HasNoosphereNetworkLevel"))
                return new Val { V = J.Num((refs[i]["data"] as JsonObject)?["SimulationData"]?["Level"]), Obj = name, Path = $"references.RefIds[{i}].data.SimulationData.Level" };
        return null;
    }
}

/// <summary>Small helpers for reading JsonNode trees.</summary>
public static class J
{
    public static IEnumerable<JsonNode> Arr(JsonNode n) => n is JsonArray a ? a : Enumerable.Empty<JsonNode>();

    public static string Str(JsonNode n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static double? Num(JsonNode n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
        if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
        if (v.TryGetValue<JsonElement>(out var e) && e.ValueKind == JsonValueKind.Number) return e.GetDouble();
        return null;
    }

    public static long? Long(JsonNode n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<JsonElement>(out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var x)) return x;
        if (v.TryGetValue<double>(out var d)) return (long)d;
        return null;
    }
}
