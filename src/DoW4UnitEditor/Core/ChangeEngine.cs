using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DoW4UnitEditor.Core;

/// <summary>One line of a change list:  &lt;target&gt; &lt;field&gt; = &lt;value&gt;</summary>
public sealed class Change
{
    public string Target;   // identifier with * ? wildcards, or "build:<unit>"
    public string Field;
    public string Value;
    public string Source;   // "file:line" for messages
    public string Comment;  // optional trailing comment

    /// <summary>Set for changes generated from a group/wildcard: objects without the field are skipped quietly.</summary>
    public bool Expanded;

    public bool IsBuild => Target.StartsWith("build:", StringComparison.OrdinalIgnoreCase);
    public bool IsGroup => Target.StartsWith("group:", StringComparison.OrdinalIgnoreCase);
    public bool IsWildcard => Expanded || IsGroup || Target.IndexOfAny(new[] { '*', '?' }) >= 0;
    public string Key => (Target + "|" + Field).ToLowerInvariant();

    public override string ToString()
    {
        var left = IsBuild ? $"build {Target[6..]}" : Target;
        var s = $"{left,-50} {Field,-14} = {Value}";
        return string.IsNullOrEmpty(Comment) ? s : $"{s}   # {Comment}";
    }
}

public sealed class ChangeException : Exception
{
    public ChangeException(string msg) : base(msg) { }
}

/// <summary>Parses and writes change lists (same format as tools/dow4_mod.py).</summary>
public static class ChangeList
{
    public static List<Change> Parse(string text, string sourceName = "list")
    {
        var res = new List<Change>();
        var lines = text.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            var hash = raw.IndexOf('#');
            var comment = hash >= 0 ? raw[(hash + 1)..].Trim() : null;
            var line = (hash >= 0 ? raw[..hash] : raw).Trim();
            if (line.Length == 0) continue;
            var src = $"{sourceName}:{i + 1}";
            var eq = line.LastIndexOf('=');
            if (eq < 0) throw new ChangeException($"{src}: missing '='  ->  {raw.Trim()}");
            var parts = line[..eq].Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var value = line[(eq + 1)..].Trim();
            if (value.Length == 0) throw new ChangeException($"{src}: missing value");
            if (parts.Length > 0 && parts[0].Equals("build", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length != 3) throw new ChangeException($"{src}: use  build <unit> <field> = value");
                res.Add(new Change { Target = "build:" + parts[1], Field = parts[2], Value = value, Source = src, Comment = comment });
            }
            else
            {
                if (parts.Length != 2) throw new ChangeException($"{src}: use  <target> <field> = value");
                res.Add(new Change { Target = parts[0], Field = parts[1], Value = value, Source = src, Comment = comment });
            }
        }
        return res;
    }

    public static string Write(IEnumerable<Change> changes, string header = null)
    {
        var sb = new StringBuilder();
        if (header != null) foreach (var h in header.Split('\n')) sb.AppendLine("# " + h.TrimEnd());
        foreach (var c in changes) sb.AppendLine(c.ToString());
        return sb.ToString();
    }
}

/// <summary>
/// Applies change lists to copies of the raw data objects (JSON). Port of tools/dow4_mod.py.
/// The same result is later written into the bundles by BundleWriter.
/// </summary>
public static class ChangeEngine
{
    public static readonly Dictionary<string, int> Resources = new(StringComparer.OrdinalIgnoreCase)
    {
        ["req"] = 0, ["requisition"] = 0, ["power"] = 1, ["waaagh"] = 3, ["noosphere"] = 4, ["dominion"] = 5,
    };

    // prefix -> shortcut -> (path, skirmish override key)
    static readonly Dictionary<string, Dictionary<string, (string Path, string OKey)>> Short = new()
    {
        ["unit_"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["squad"] = ("Models[0].Amount", null),
            ["armor"] = ("SimulationData._armor", "OVERRIDE_KEY_Armor"),
            ["invuln"] = ("SimulationData._invulnerabilitySave", "OVERRIDE_KEY_InvulnerabilitySave"),
            ["vision"] = ("SimulationData.VisionRange", null),
            ["range"] = ("SimulationData._rangedCombatRange", null),
            ["melee_range"] = ("SimulationData.MeleeCombatRange", null),
            ["upkeep"] = ("SimulationData._requisitionUpkeep", null),
            ["retreat_speed"] = ("SimulationData.RetreatSpeed", null),
            ["retreat_time"] = ("SimulationData._forcedRetreatTime", "OVERRIDE_KEY_RetreatTime"),
        },
        ["md_"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["health"] = ("SimulationData._maxHealth", "OVERRIDE_KEY_Health"),
            ["speed"] = ("RunSpeed", null),
            ["aoc"] = ("SimulationData._armourOfContempt", "OVERRIDE_KEY_ArmourOfContempt"),
        },
        ["vehicle_"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["health"] = ("SimulationData._maxHealth", "OVERRIDE_KEY_Health"),
            ["speed"] = ("SimulationData.MotionSpeed", null),
        },
        ["wpn_"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["damage"] = ("Damage", "OVERRIDE_KEY_Damage"),
            ["blast"] = ("AreaBlastDamage", "OVERRIDE_KEY_BlastDamage"),
            ["ap"] = ("ArmorPenetration", "OVERRIDE_KEY_ArmorPenetration"),
            ["range"] = ("OptimalRange", null),
            ["max_range"] = ("MaxRange", "OVERRIDE_KEY_MaxRange"),
            ["cooldown"] = ("CooldownDuration", null),
        },
        ["res_"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["time"] = ("SimulationData._duration", null),
        },
        ["upg_"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["time"] = ("SimulationData._upgradeTime", "OVERRIDE_KEY_UpgradeTime"),
        },
        // reinforcement abilities (abi_*_reinforcement*): seconds per model, cost share, heal/repair amount
        ["abi_"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["spawn_interval"] = ("SpawnInterval", null),
            ["reinforce_cost"] = ("SimulationData.CostPercent", null),
            ["aid"] = ("SimulationData.AidAmount", null),
            ["aid_period"] = ("SimulationData.AidPeriod", null),
        },
    };

    public sealed class Result
    {
        /// <summary>Modified copies, keyed by (bundle, pathId).</summary>
        public Dictionary<(string Bundle, long PathId), RawObject> Modified = new();
        public List<string> Log = new();
        /// <summary>Managed-reference classes that must be copied into a bundle: class -> donor bundle.</summary>
        public Dictionary<string, string> TypeDonors = new();
        /// <summary>Lines that were skipped in lenient mode (e.g. old profiles with removed fields).</summary>
        public List<string> Warnings = new();
        public IEnumerable<string> Bundles => Modified.Keys.Select(k => k.Bundle).Distinct();
    }

    public static bool Match(string name, string pattern)
    {
        var rx = "^" + Regex.Escape(pattern.ToLowerInvariant()).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
        return Regex.IsMatch(name.ToLowerInvariant(), rx);
    }

    /// <summary>Apply all changes in order. Throws ChangeException on the first invalid line.</summary>
    public static Result Apply(List<Change> changes, List<RawObject> objs, bool lenient = false)
    {
        var res = new Result();
        var names = objs.Select(o => o.Name).Distinct().ToList();

        RawObject Working(RawObject o)
        {
            var key = (o.Bundle, o.PathId);
            if (!res.Modified.TryGetValue(key, out var w))
                res.Modified[key] = w = new RawObject { Bundle = o.Bundle, PathId = o.PathId, Name = o.Name, Data = (JsonObject)o.Data.DeepClone() };
            return w;
        }

        var idx = new ObjIndex(objs);
        _types = null; _objs = objs; _result = res; _levelsXpDone = new();
        var buildRefs = idx.BuildRefs;

        // the XP factor for extra levels needs the levels to exist first
        foreach (var c in changes.OrderBy(c => c.Field.Equals("levels_xp", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
        {
            try
            {
                ApplyOne(c);
            }
            catch (ChangeException ex) when (lenient)
            {
                res.Warnings.Add(ex.Message);
                res.Log.Add($"  SKIPPED {c.Source}: {ex.Message}");
            }
        }

        void ApplyOne(Change c)
        {
            if (c.IsGroup)
            {
                var targets = ExpandGroup(idx, c.Target, c.Field, c.Source);
                foreach (var t in targets)
                {
                    var w = Working(t.Obj);
                    var sub = new Change { Target = t.Obj.Name, Field = t.Field, Value = c.Value, Source = c.Source, Expanded = true };
                    if (t.BuildIdx >= 0)
                    {
                        var sd = (JsonObject)Linker.Refs(w.Data)[t.BuildIdx]["data"]["SimulationData"];
                        if (t.Field == "*cost")
                            foreach (var type in ResourceTypes(sd["_buildCost"] as JsonArray))
                                ApplyBuild(new Change { Target = "build:" + t.Unit, Field = Res.Key(type), Value = c.Value, Source = c.Source, Expanded = true },
                                           sd, t.Unit, w.Name, res.Log);
                        else
                            ApplyBuild(new Change { Target = "build:" + t.Unit, Field = t.Field, Value = c.Value, Source = c.Source, Expanded = true },
                                       sd, t.Unit, w.Name, res.Log);
                    }
                    else if (t.Field == "*cost")
                    {
                        var sd = w.Data["SimulationData"] as JsonObject;
                        var arr = (sd?["Cost"] ?? sd?["_buildCost"] ?? sd?["_upgradeCost"]) as JsonArray;
                        foreach (var type in ResourceTypes(arr))
                        {
                            sub.Field = Res.Key(type);
                            ApplyObject(sub, w, res.Log);
                        }
                    }
                    else
                        ApplyObject(sub, w, res.Log);
                }
                return;
            }
            if (c.IsBuild)
            {
                var pat = c.Target[6..];
                var hits = buildRefs.Where(b => Match(b.Unit, pat)).ToList();
                if (hits.Count == 0)
                    throw new ChangeException($"{c.Source}: no building builds a unit matching '{pat}'" + Suggest(names, pat, true));
                foreach (var h in hits)
                {
                    var w = Working(h.Obj);
                    var r = Linker.Refs(w.Data)[h.Idx];
                    ApplyBuild(c, (JsonObject)r["data"]["SimulationData"], h.Unit, w.Name, res.Log);
                }
                return;
            }
            var matched = objs.Where(o => Match(o.Name, c.Target)).ToList();
            if (matched.Count == 0)
                throw new ChangeException($"{c.Source}: nothing matches '{c.Target}'" + Suggest(names, c.Target, false));
            foreach (var o in matched)
                ApplyObject(c, Working(o), res.Log);
        }

        // drop objects that ended up unchanged (e.g. only skipped by wildcards)
        foreach (var key in res.Modified.Keys.ToList())
        {
            var orig = objs.First(o => o.Bundle == key.Bundle && o.PathId == key.PathId);
            if (JsonNode.DeepEquals(orig.Data, res.Modified[key].Data)) res.Modified.Remove(key);
        }
        return res;
    }

    // ------------------------------------------------------------------ groups

    /// <summary>Lookups shared by build options and groups.</summary>
    public sealed class ObjIndex
    {
        public readonly List<RawObject> Objs;
        public readonly Dictionary<long, string> NameByPid = new();
        public readonly List<(RawObject Obj, int Idx, string Unit)> BuildRefs = new();
        VetEffects.TypeIndex _types;
        public VetEffects.TypeIndex Types => _types ??= new VetEffects.TypeIndex(Objs);

        public ObjIndex(List<RawObject> objs)
        {
            Objs = objs;
            foreach (var o in objs) NameByPid.TryAdd(o.PathId, o.Name);
            foreach (var o in objs.Where(o => o.Name.StartsWith("bdg_")))
            {
                var refs = Linker.Refs(o.Data);
                for (int i = 0; i < refs.Count; i++)
                {
                    if (Linker.ClassOf(refs[i]) != "UnitBuildOptionData") continue;
                    var pid = J.Long((refs[i]["data"] as JsonObject)?["Unit"]?["m_PathID"]);
                    var unit = pid != null && NameByPid.TryGetValue(pid.Value, out var un) ? un
                        : (J.Str((refs[i]["data"] as JsonObject)?["EditorDisplayName"]) ?? "").Split('|').Last().Trim();
                    BuildRefs.Add((o, i, unit));
                }
            }
        }
    }

    public sealed class GroupTarget
    {
        public RawObject Obj;
        public string Field;      // engine field, or "*cost" = every resource in the cost list
        public int BuildIdx = -1; // >= 0: build option inside a building
        public string Unit;
    }

    public static readonly string[] GroupCategories = { "infantry", "vehicles", "heroes", "buildings", "general" };

    /// <summary>Fields per group category: (field, label). Values are always applied to ALL variants
    /// (skirmish, campaign, Last Stand, templates) relative to each one's own current value.</summary>
    public static readonly Dictionary<string, (string Field, string Label)[]> GroupFields = new()
    {
        ["infantry"] = new[] { ("health", "Health"), ("damage", "Weapon damage"), ("armor", "Armor"), ("speed", "Speed"),
                               ("cost", "Build cost (all resources)"), ("time", "Build time"), ("upkeep", "Upkeep"), ("range", "Ranged range"),
                               ("reinforce_time", "Reinforcement time per model"), ("reinforce_cost", "Reinforcement cost") },
        ["vehicles"] = new[] { ("health", "Health"), ("damage", "Weapon damage"), ("armor", "Armor"), ("speed", "Speed"),
                               ("cost", "Build cost (all resources)"), ("time", "Build time"), ("upkeep", "Upkeep"), ("range", "Ranged range"),
                               ("repair", "Field repair amount") },
        ["heroes"] = new[] { ("health", "Health"), ("damage", "Weapon damage"), ("armor", "Armor"), ("speed", "Speed"),
                             ("cost", "Build cost (all resources)"), ("time", "Build time"), ("upkeep", "Upkeep"), ("range", "Ranged range") },
        ["buildings"] = new[] { ("health", "Health"), ("armor", "Armor"), ("cost", "Construction cost (all resources)") },
        ["general"] = new[] { ("research_cost", "Research cost (all resources)"), ("research_time", "Research time"), ("xp", "Veterancy XP needed") },
    };

    /// <summary>Resource types present in a cost list (entries with amount 0 are left out).</summary>
    static IEnumerable<int> ResourceTypes(JsonArray arr) =>
        J.Arr(arr).Where(e => (J.Num(e?["Amount"]) ?? double.NaN) != 0)
                  .Select(e => (int)(J.Num(e?["TypeOfResource"]) ?? -1)).Where(t => t >= 0 && Res.ByType.ContainsKey(t)).Distinct().ToList();

    /// <summary>Expands "group:&lt;faction&gt;:&lt;category&gt;" + field into concrete targets.</summary>
    public static List<GroupTarget> ExpandGroup(ObjIndex idx, string target, string field, string src = "group")
    {
        var p = target.Split(':');
        if (p.Length != 3) throw new ChangeException($"{src}: use  group:<faction>:<category>  (e.g. group:ork:infantry)");
        var fac = p[1].ToLowerInvariant();
        var cat = p[2].ToLowerInvariant();
        if (fac == "all")
            // every faction, each with its own rules (shared abilities etc.); objects only once
            return Linker.FactionList
                .SelectMany(f => ExpandGroup(idx, $"group:{f.Key}:{cat}", field, src))
                .DistinctBy(t => (t.Obj.Bundle, t.Obj.PathId, t.Field, t.BuildIdx))
                .ToList();
        if (!GroupFields.TryGetValue(cat, out var fields))
            throw new ChangeException($"{src}: unknown group '{cat}' – use {string.Join(", ", GroupCategories)}");
        var f = field.ToLowerInvariant();
        bool vetEff = (cat == "infantry" || cat == "vehicles" || cat == "heroes") && ((f.StartsWith("+") || f.StartsWith("-")) && f.EndsWith("/level") || f == "levels" || f == "levels_xp" || f == "models_per_level");
        if (vetEff && f != "levels" && f != "levels_xp" && f != "models_per_level" && VetEffects.Find(field[1..^6]) == null)
            throw new ChangeException($"{src}: unknown effect '{field[1..^6]}'. Known: {string.Join(", ", VetEffects.All.Select(x => x.Key))}");
        if (!vetEff && !fields.Any(x => x.Field == f))
            throw new ChangeException($"{src}: group {cat} supports {string.Join(", ", fields.Select(x => x.Field))}");

        var objs = idx.Objs;
        bool Of(RawObject o, string pre) => o.Name.StartsWith(pre + "_" + fac + "_", StringComparison.OrdinalIgnoreCase);
        var res = new List<GroupTarget>();

        if (cat == "infantry" || cat == "vehicles" || cat == "heroes")
        {
            var units = objs.Where(o => Of(o, "unit") && o.Data["SimulationData"] is JsonObject && UnitCategory(o, idx) == cat).ToList();
            // models / vehicles of exactly these units (heroes have their own)
            var memberNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var u in units)
            {
                foreach (var m in J.Arr(u.Data["Models"]))
                    if (J.Long(m?["Model"]?["m_PathID"]) is long mp && idx.NameByPid.TryGetValue(mp, out var mn)) memberNames.Add(mn);
                foreach (var v in J.Arr(u.Data["Vehicles"]))
                    if (J.Long(v?["Vehicle"]?["m_PathID"]) is long vp && idx.NameByPid.TryGetValue(vp, out var vn)) memberNames.Add(vn);
            }
            var members = objs.Where(o => memberNames.Contains(o.Name) && (o.Name.StartsWith("md_") || o.Name.StartsWith("vehicle_"))).ToList();
            var unitNames = units.Select(u => u.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (vetEff)
            {
                // veterancy files of these units (skirmish twin where it exists)
                var byName = objs.Where(o => o.Name.StartsWith("vet_")).GroupBy(o => o.Name).ToDictionary(g => g.Key, g => g.First());
                var vets = new HashSet<string>();
                var vetCats = VetCategories(objs, idx, fac);
                foreach (var u in units)
                {
                    var pid = J.Long(u.Data["VeterancyData"]?["m_PathID"]);
                    if (pid == null || !idx.NameByPid.TryGetValue(pid.Value, out var vn)) continue;
                    if (!vn.StartsWith($"vet_{fac}_", StringComparison.OrdinalIgnoreCase)) continue;   // shared/debug files
                    if (vetCats.TryGetValue(vn, out var vc) && !vc.Contains(cat)) continue;            // e.g. a hero's Last Stand variant
                    vets.Add(vn);
                    if (byName.ContainsKey(vn + "_skirmish")) vets.Add(vn + "_skirmish");
                }
                foreach (var vn in vets.OrderBy(x => x))
                    if (byName.TryGetValue(vn, out var vo)) res.Add(new GroupTarget { Obj = vo, Field = field });
                return res;
            }
            switch (f)
            {
                case "health":
                case "speed":
                    res.AddRange(members.Select(o => new GroupTarget { Obj = o, Field = f }));
                    break;
                case "damage":
                    var wpids = new HashSet<string>();
                    foreach (var m in members)
                        foreach (var r in Linker.Refs(m.Data))
                        {
                            var pid = J.Long((r["data"] as JsonObject)?["WeaponSharedData"]?["m_PathID"]);
                            if (pid != null && idx.NameByPid.TryGetValue(pid.Value, out var wn) && wn.StartsWith("wpn_")) wpids.Add(wn);
                        }
                    foreach (var w in objs.Where(o => wpids.Contains(o.Name)))
                    {
                        res.Add(new GroupTarget { Obj = w, Field = "damage" });
                        if ((J.Num(w.Data["AreaBlastDamage"]) ?? 0) > 0) res.Add(new GroupTarget { Obj = w, Field = "blast" });
                    }
                    break;
                case "armor":
                case "upkeep":
                case "range":
                    res.AddRange(units.Select(o => new GroupTarget { Obj = o, Field = f }));
                    break;
                case "reinforce_time":
                case "reinforce_cost":
                case "repair":
                    // reinforcement abilities used by these units - only those no other faction uses
                    var abiUsers = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var uo in objs.Where(o => o.Name.StartsWith("unit_")))
                        foreach (var r in Linker.Refs(uo.Data).Where(r => Linker.ClassOf(r) == "ExecuteAbilityOrder"))
                        {
                            var apid = J.Long((r["data"] as JsonObject)?["Ability"]?["m_PathID"]);
                            if (apid != null && idx.NameByPid.TryGetValue(apid.Value, out var an) && an.Contains("reinforcement") && !an.Contains("hero"))
                                (abiUsers.TryGetValue(an, out var us) ? us : abiUsers[an] = new()).Add(uo.Name);
                        }
                    foreach (var (an, us) in abiUsers.OrderBy(k => k.Key))
                    {
                        if (!us.Any(unitNames.Contains)) continue;
                        if (us.Any(u => !u.StartsWith("unit_" + fac + "_", StringComparison.OrdinalIgnoreCase))) continue;   // shared with other factions
                        var ao = objs.FirstOrDefault(o => o.Name == an);
                        if (ao == null) continue;
                        if (f == "reinforce_time" && (J.Num(ao.Data["SpawnInterval"]) ?? 0) > 0)
                            res.Add(new GroupTarget { Obj = ao, Field = "spawn_interval" });
                        if (f == "reinforce_cost" && (J.Num(ao.Data["SimulationData"]?["CostPercent"]) ?? 0) > 0)
                            res.Add(new GroupTarget { Obj = ao, Field = "reinforce_cost" });
                        if (f == "repair" && (J.Num(ao.Data["SimulationData"]?["AidAmount"]) ?? 0) > 0)
                            res.Add(new GroupTarget { Obj = ao, Field = "aid" });
                    }
                    break;
                case "cost":
                case "time":
                    foreach (var b in idx.BuildRefs.Where(b => unitNames.Contains(b.Unit)))
                        res.Add(new GroupTarget { Obj = b.Obj, BuildIdx = b.Idx, Unit = b.Unit, Field = f == "cost" ? "*cost" : "time" });
                    break;
            }
        }
        else if (cat == "buildings")
        {
            if (f == "cost")
                res.AddRange(objs.Where(o => Of(o, "con")).Select(o => new GroupTarget { Obj = o, Field = "*cost" }));
            else
                res.AddRange(objs.Where(o => Of(o, "bdg") && Linker.Refs(o.Data).Any(r => Linker.ClassOf(r) == "FinishedStructurePhaseData"))
                                 .Select(o => new GroupTarget { Obj = o, Field = f }));
        }
        else // general
        {
            if (f == "research_cost") res.AddRange(objs.Where(o => Of(o, "res")).Select(o => new GroupTarget { Obj = o, Field = "*cost" }));
            if (f == "research_time") res.AddRange(objs.Where(o => Of(o, "res")).Select(o => new GroupTarget { Obj = o, Field = "time" }));
            if (f == "xp") res.AddRange(objs.Where(o => Of(o, "vet")).Select(o => new GroupTarget { Obj = o, Field = "xp" }));
        }
        return res;
    }

    static bool IsVehicleUnit(RawObject u) => J.Arr(u.Data["Vehicles"]).Any();

    /// <summary>
    /// Which categories a veterancy file belongs to. A file can be used by several unit variants
    /// (e.g. a hero's skirmish unit and its Last Stand copy, which counts as infantry). The skirmish
    /// variants (_default) decide; without them the variants except Last Stand (_tls); else all.
    /// A file used by skirmish units of two categories stays in both (e.g. vet_imp_sentinel is also
    /// the veterancy of the Imperial Commander and Veteran heroes in skirmish).
    /// </summary>
    static Dictionary<string, HashSet<string>> VetCategories(List<RawObject> objs, ObjIndex idx, string fac)
    {
        var users = new Dictionary<string, List<(string Unit, string Cat)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in objs)
        {
            if (!o.Name.StartsWith($"unit_{fac}_", StringComparison.OrdinalIgnoreCase) || o.Data["SimulationData"] is not JsonObject) continue;
            var pid = J.Long(o.Data["VeterancyData"]?["m_PathID"]);
            if (pid == null || !idx.NameByPid.TryGetValue(pid.Value, out var vn)) continue;
            if (!users.TryGetValue(vn, out var l)) users[vn] = l = new();
            l.Add((o.Name, UnitCategory(o, idx)));
        }
        static bool IsTls(string n) => n.EndsWith("_tls", StringComparison.OrdinalIgnoreCase) || n.Contains("_tls_", StringComparison.OrdinalIgnoreCase);
        var res = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (vn, l) in users)
        {
            var pick = l.Where(x => x.Unit.EndsWith("_default", StringComparison.OrdinalIgnoreCase)).ToList();
            if (pick.Count == 0) pick = l.Where(x => !IsTls(x.Unit)).ToList();
            if (pick.Count == 0) pick = l;
            res[vn] = pick.Select(x => x.Cat).ToHashSet();
        }
        return res;
    }

    public static bool IsHeroName(string unit) => unit.Contains("uniq", StringComparison.OrdinalIgnoreCase);

    /// <summary>infantry / vehicles / heroes - heroes: "uniq" units or units using a hero reinforcement ability.</summary>
    public static string UnitCategory(RawObject u, ObjIndex idx)
    {
        if (IsHeroName(u.Name)) return "heroes";
        foreach (var r in Linker.Refs(u.Data).Where(r => Linker.ClassOf(r) == "ExecuteAbilityOrder"))
            if (J.Long((r["data"] as JsonObject)?["Ability"]?["m_PathID"]) is long p && idx.NameByPid.TryGetValue(p, out var an) && an.Contains("hero_reinforcement"))
                return "heroes";
        return IsVehicleUnit(u) ? "vehicles" : "infantry";
    }

    static string Suggest(List<string> names, string pat, bool units)
    {
        var key = pat.ToLowerInvariant().Replace("*", "").Replace("?", "").Trim('_');
        var parts = key.Split('_').Where(p => p.Length > 2).ToList();
        var close = names.Where(n => (!units || n.StartsWith("unit_") && n.EndsWith("_default")) && parts.Any(p => n.Contains(p)))
                         .OrderBy(n => n).Take(10).ToList();
        return close.Count > 0 ? "\n  Did you mean: " + string.Join(", ", close) : "";
    }

    // ------------------------------------------------------------------ value math

    /// <summary>Largest value a change may produce from a normal game value (guards against typos like 1e10).</summary>
    const double MaxValue = 1e9;

    public static double Calc(double old, string spec)
    {
        spec = spec.Trim();
        bool pct = spec.EndsWith("%");
        if (pct) spec = spec[..^1].Trim();
        // NaN / Infinity are accepted by double.TryParse but would corrupt the game data
        double P(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d
            : throw new ChangeException($"'{s}' is not a number");
        if (spec.Length == 0) throw new ChangeException("empty value");
        double r;
        if ("xX*".Contains(spec[0])) r = old * P(spec[1..]);
        else if ((spec[0] == '+' || spec[0] == '-') && !pct) r = old + P(spec);
        else r = pct ? P(spec) / 100 : P(spec);
        // NaN only comes from a NaN override ("keep base value") and stays NaN on purpose
        if (double.IsInfinity(r) || (Math.Abs(r) > MaxValue && !(Math.Abs(old) > MaxValue)))
            throw new ChangeException($"'{spec}' gives {r:G4}, which is out of range (max {MaxValue:G0})");
        return r;
    }

    static JsonNode NumLike(JsonNode old, double v)
    {
        if (old is JsonValue ov && (ov.TryGetValue<int>(out _) || ov.TryGetValue<long>(out _)))
            return JsonValue.Create((long)Math.Round(v, MidpointRounding.AwayFromZero));
        if (old is JsonValue ev && ev.TryGetValue<JsonElement>(out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out _) && !e.GetRawText().Contains('.'))
            return JsonValue.Create((long)Math.Round(v, MidpointRounding.AwayFromZero));
        return JsonValue.Create(v);
    }

    static string F(double d) => Val.Fmt(d);

    // ------------------------------------------------------------------ paths

    static readonly Regex Tok = new(@"([^.\[\]]+)|\[(\d+)\]", RegexOptions.Compiled);

    static List<object> Tokens(string path) =>
        Tok.Matches(path).Select(m => m.Groups[1].Success ? (object)m.Groups[1].Value : int.Parse(m.Groups[2].Value)).ToList();

    static JsonNode Get(JsonNode d, string path)
    {
        foreach (var t in Tokens(path))
        {
            d = t is int i ? (d as JsonArray)?.ElementAtOrDefault(i) : (d as JsonObject)?[(string)t];
            if (d == null) return null;
        }
        return d;
    }

    static bool Set(JsonNode root, string path, JsonNode value)
    {
        var toks = Tokens(path);
        JsonNode d = root;
        foreach (var t in toks.Take(toks.Count - 1))
        {
            d = t is int i ? (d as JsonArray)?.ElementAtOrDefault(i) : (d as JsonObject)?[(string)t];
            if (d == null) return false;
        }
        var last = toks[^1];
        if (last is int li && d is JsonArray arr && li < arr.Count) { arr[li] = value; return true; }
        if (last is string ls && d is JsonObject obj && obj.ContainsKey(ls)) { obj[ls] = value; return true; }
        return false;
    }

    // ------------------------------------------------------------------ skirmish overrides

    static bool FixOverride(JsonObject container, string key, Func<string, string, string> newRaw)
    {
        var arr = (container?["_skirmishOverrides"] as JsonObject)?["_serializedOverrideEntries"] as JsonArray;
        if (arr == null) return false;
        for (int i = 0; i < arr.Count; i++)
        {
            var s = J.Str(arr[i]);
            if (string.IsNullOrEmpty(s)) continue;
            var p = s.Split('|', 3);
            if (p.Length == 3 && p[1] == key)
            {
                arr[i] = $"{p[0]}|{key}|{newRaw(p[0], p[2])}";
                return true;
            }
        }
        return false;
    }

    /// <summary>Applies the same change spec to the skirmish override value (if the object has one).
    /// Relative specs (x1.5, +10) are computed from the override's own value, not from the base value.
    /// Returns the old/new override value, or null if there is no override.</summary>
    static (double Old, double New)? FixNumOverride(JsonObject container, string key, string spec)
    {
        if (key == null) return null;
        (double, double)? res = null;
        FixOverride(container, key, (type, raw) =>
        {
            double old = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var o) ? o : 0;
            double nv = Calc(old, spec);
            if (type == "Int") nv = Math.Round(nv, MidpointRounding.AwayFromZero);
            res = (old, nv);
            return type == "Int" ? ((long)nv).ToString(CultureInfo.InvariantCulture) : nv.ToString("0.0###########", CultureInfo.InvariantCulture);
        });
        return res;
    }

    static string OvNote((double Old, double New)? ov) =>
        ov is { } o ? $"  (skirmish override {F(o.Old)} -> {F(o.New)})" : "";

    static List<string> OverridesOf(JsonObject container) =>
        J.Arr((container?["_skirmishOverrides"] as JsonObject)?["_serializedOverrideEntries"]).Select(J.Str).Where(s => !string.IsNullOrEmpty(s)).ToList();

    // ------------------------------------------------------------------ costs

    /// <summary>field = "cost" (main/first resource) or a resource name. Returns false if field is not a cost field.</summary>
    static bool SetCost(JsonArray arr, string field, Change c, JsonObject overrideContainer, string label, List<string> log)
    {
        int? rtype;
        if (field.Equals("cost", StringComparison.OrdinalIgnoreCase)) rtype = null;
        else if (Resources.TryGetValue(field, out var t)) rtype = t;
        else return false;

        if (arr == null || arr.Count == 0) throw new ChangeException($"{c.Source}: {label} has no cost entries");
        var entry = rtype == null ? arr[0] as JsonObject
            : arr.OfType<JsonObject>().FirstOrDefault(e => (int)(J.Num(e["TypeOfResource"]) ?? -1) == rtype);
        if (entry == null)
        {
            if (c.IsWildcard) { log.Add($"  {label}: skipped, no {field} cost"); return true; }
            var have = string.Join(", ", arr.OfType<JsonObject>().Select(e => Res.Key((int)(J.Num(e["TypeOfResource"]) ?? -1))));
            throw new ChangeException($"{c.Source}: {label} has no {field} cost (has: {have})");
        }
        int type = (int)(J.Num(entry["TypeOfResource"]) ?? 0);
        double old = J.Num(entry["Amount"]) ?? 0;
        double nv = Math.Round(Calc(old, c.Value), MidpointRounding.AwayFromZero);
        entry["Amount"] = JsonValue.Create(nv);
        (double, double)? ov = null;
        if (overrideContainer != null)
            FixOverride(overrideContainer, "OVERRIDE_KEY_ResourceCost", (_, raw) =>
            {
                // NaN in an override = "keep base value": a relative change keeps it NaN (the base value
                // is scaled already), an absolute value replaces it
                var a = CostArray.Parse(raw);
                int i = a.FindIndex(e => e.Type == type);
                if (i >= 0)
                {
                    double o = a[i].Amount;
                    double n = Calc(o, c.Value);
                    if (!double.IsNaN(n)) n = Math.Round(n, MidpointRounding.AwayFromZero);
                    a[i] = (type, n);
                    ov = (o, n);
                }
                return CostArray.Write(a);
            });
        log.Add($"  {label}: {Res.Key(type)} cost {F(old)} -> {F(nv)}" + OvNote(ov));
        return true;
    }

    // ------------------------------------------------------------------ apply one change

    static void ApplyBuild(Change c, JsonObject sd, string unit, string building, List<string> log)
    {
        var label = $"build {unit} (in {building})";
        if (c.Field.Equals("time", StringComparison.OrdinalIgnoreCase))
        {
            double old = J.Num(sd["_buildTime"]) ?? 0, nv = Calc(old, c.Value);
            sd["_buildTime"] = JsonValue.Create(nv);
            var ov = FixNumOverride(sd, "OVERRIDE_KEY_Duration", c.Value);
            log.Add($"  {label}: time {F(old)} -> {F(nv)}" + OvNote(ov));
            return;
        }
        if (!SetCost(sd["_buildCost"] as JsonArray, c.Field, c, sd, label, log))
            throw new ChangeException($"{c.Source}: build supports time, cost, {string.Join(", ", Resources.Keys)}");
    }

    [ThreadStatic] static VetEffects.TypeIndex _types;
    [ThreadStatic] static List<RawObject> _objs;
    // vet files that already got an XP factor (a file can be in two groups, e.g. a hero that is also infantry)
    [ThreadStatic] static HashSet<string> _levelsXpDone;
    [ThreadStatic] static Result _result;

    static void ApplyObject(Change c, RawObject w, List<string> log)
    {
        var name = w.Name; var d = w.Data; var f = c.Field;
        var fl = f.ToLowerInvariant();

        // ---- veterancy effects: +EFFECT/level = 5%   -EFFECT/level = 0
        if (name.StartsWith("vet_") && (f.StartsWith("+") || f.StartsWith("-")) && fl.EndsWith("/level"))
        {
            var key = f[1..^6];
            var eff = VetEffects.Find(key) ?? throw new ChangeException(
                $"{c.Source}: unknown effect '{key}'. Known: {string.Join(", ", VetEffects.All.Select(x => x.Key))}");
            if (f[0] == '-')
            {
                if (!VetEffects.Remove(d, name, eff, log))
                {
                    if (c.IsWildcard) { log.Add($"  {name}: skipped, has no {eff.Key} effect"); return; }
                    throw new ChangeException($"{c.Source}: {name} has no {eff.Key} effect");
                }
                return;
            }
            _types ??= new VetEffects.TypeIndex(_objs);
            try { VetEffects.Add(d, name, w.Bundle, eff, c.Value, _types, _result.TypeDonors, log); }
            catch (ChangeException ex) { throw new ChangeException($"{c.Source}: {ex.Message}"); }
            return;
        }

        // ---- veterancy
        if (name.StartsWith("vet_"))
        {
            if (fl == "xp")
            {
                var lv = J.Arr(d["RequiredExperiencePerLevel"]).OfType<JsonObject>().ToList();
                var before = lv.Select(x => J.Num(x["ExperiencePoints"]) ?? 0).ToList();
                foreach (var x in lv) x["ExperiencePoints"] = NumLike(x["ExperiencePoints"], Calc(J.Num(x["ExperiencePoints"]) ?? 0, c.Value));
                log.Add($"  {name}: xp [{string.Join(", ", before.Select(F))}] -> [{string.Join(", ", lv.Select(x => F(J.Num(x["ExperiencePoints"]) ?? 0)))}]");
                return;
            }
            if (fl == "models_per_level")
            {
                _types ??= new VetEffects.TypeIndex(_objs);
                VetEffects.SetModelsPerLevel(d, name, w.Bundle, (int)Math.Round(Calc(0, c.Value)), _types, _result.TypeDonors, log);
                return;
            }
            if (fl == "levels_xp")
            {
                if (!_levelsXpDone.Add(name + "|" + c.Value)) return;
                var orig = _objs.FirstOrDefault(o => o.Name == name);
                int vanilla = orig != null ? J.Arr(orig.Data["RequiredExperiencePerLevel"]).Count() : 10;
                VetEffects.ScaleExtraLevelXp(d, name, vanilla, Calc(1, c.Value), log);
                return;
            }
            if (fl == "levels")
            {
                int n = (int)Math.Round(Calc(J.Arr(d["RequiredExperiencePerLevel"]).Count(), c.Value));
                VetEffects.SetLevels(d, name, n, log);
                return;
            }
            if (fl.EndsWith("/level"))
            {
                var buff = f[..^6];
                var lb = J.Arr(d["LevelBuffs"]).OfType<JsonObject>().FirstOrDefault(b => string.Equals(J.Str(b["BuffName"]), buff, StringComparison.OrdinalIgnoreCase));
                if (lb == null)
                {
                    var have = string.Join(", ", J.Arr(d["LevelBuffs"]).Select(b => J.Str(b?["BuffName"])));
                    if (c.IsWildcard) { log.Add($"  {name}: skipped, has no {buff} buff (has {have})"); return; }
                    throw new ChangeException($"{c.Source}: {name} has no buff '{buff}'. Available: {have}");
                }
                var ms = J.Arr(lb["ModifiersPerLevel"]).OfType<JsonObject>().ToList();
                var kind = "RelativeModifier";
                if (ms.All(m => (J.Num(m["RelativeModifier"]) ?? 0) == 0) && ms.Any(m => (J.Num(m["AbsoluteModifier"]) ?? 0) != 0))
                    kind = "AbsoluteModifier";
                var before = ms.Select(m => J.Num(m[kind]) ?? 0).ToList();
                bool mult = "xX*".Contains(c.Value.Trim()[0]);
                double step = mult ? 0 : Calc(0, c.Value);
                for (int i = 0; i < ms.Count; i++)
                    ms[i][kind] = JsonValue.Create(mult ? Calc(before[i], c.Value) : step * (i + 1));
                log.Add($"  {name}: {J.Str(lb["BuffName"])} per level [{string.Join(", ", before.Select(x => F(Math.Round(x, 4))))}] -> [{string.Join(", ", ms.Select(m => F(Math.Round(J.Num(m[kind]) ?? 0, 4))))}]");
                return;
            }
        }

        // ---- research
        if (name.StartsWith("res_"))
        {
            if (fl == "startlevel")
            {
                int n = 0;
                foreach (var r in Linker.Refs(d).Where(r => Linker.ClassOf(r) == "RegisterVeterancyStartingLevelData"))
                {
                    var sd = (JsonObject)r["data"]["SimulationData"];
                    double old = J.Num(sd["StartingLevel"]) ?? 0, nv = Calc(old, c.Value);
                    sd["StartingLevel"] = NumLike(sd["StartingLevel"], nv);
                    log.Add($"  {name}: starting level {F(old)} -> {F(Math.Round(nv))}");
                    n++;
                }
                if (n == 0)
                {
                    if (c.IsWildcard) { log.Add($"  {name}: skipped, sets no starting level"); return; }
                    throw new ChangeException($"{c.Source}: {name} does not set a starting level");
                }
                return;
            }
            if (fl == "cost" || Resources.ContainsKey(fl))
            {
                SetCost((d["SimulationData"] as JsonObject)?["Cost"] as JsonArray, f, c, null, name, log);
                return;
            }
        }

        // ---- upgrades and constructions: costs
        if ((name.StartsWith("upg_") || name.StartsWith("con_")) && (fl == "cost" || Resources.ContainsKey(fl)))
        {
            var sd = d["SimulationData"] as JsonObject;
            SetCost(sd?[name.StartsWith("upg_") ? "_upgradeCost" : "_buildCost"] as JsonArray, f, c, sd, name, log);
            return;
        }

        // ---- buildings: health / armor of the finished structure
        if (name.StartsWith("bdg_") && (fl == "health" || fl == "armor"))
        {
            var phase = Linker.Refs(d).FirstOrDefault(r => Linker.ClassOf(r) == "FinishedStructurePhaseData");
            var sd = (phase?["data"] as JsonObject)?["_simulationData"] as JsonObject;
            if (sd == null)
            {
                if (c.IsWildcard) { log.Add($"  {name}: skipped, not a finished structure"); return; }
                throw new ChangeException($"{c.Source}: {name} has no finished-structure phase");
            }
            var field = fl == "health" ? "_maxHealth" : "_armor";
            double old = J.Num(sd[field]) ?? 0, nv = Calc(old, c.Value);
            sd[field] = NumLike(sd[field], nv);
            var ov = fl == "health" ? FixNumOverride(sd, "OVERRIDE_KEY_Health", c.Value) : null;
            log.Add($"  {name}: {fl} {F(old)} -> {F(J.Num(sd[field]) ?? 0)}" + OvNote(ov));
            return;
        }

        // ---- AdMech Noosphere level requirement
        if (fl == "noosphere_level")
        {
            int n = 0;
            foreach (var r in Linker.Refs(d).Where(r => Linker.ClassOf(r).StartsWith("HasNoosphereNetworkLevel")))
            {
                var sd = (JsonObject)r["data"]["SimulationData"];
                double old = J.Num(sd["Level"]) ?? 0, nv = Math.Max(0, Calc(old, c.Value));
                sd["Level"] = NumLike(sd["Level"], nv);
                log.Add($"  {name}: required Noosphere level {F(old)} -> {F(Math.Round(nv))}");
                n++;
            }
            if (n == 0)
            {
                if (c.IsWildcard) { log.Add($"  {name}: skipped, no Noosphere requirement"); return; }
                throw new ChangeException($"{c.Source}: {name} has no Noosphere level requirement");
            }
            return;
        }

        // ---- shortcut or expert path
        string path = f, okey = null;
        foreach (var (pre, table) in Short)
            if (name.StartsWith(pre) && table.TryGetValue(f, out var sc)) { (path, okey) = sc; break; }

        var oldNode = Get(d, path);
        if (oldNode is not JsonValue || J.Num(oldNode) == null)
        {
            if (c.IsWildcard) { log.Add($"  {name}: skipped, has no field '{f}'"); return; }
            if (oldNode is JsonObject or JsonArray) throw new ChangeException($"{c.Source}: '{path}' in {name} is not a single value");
            throw new ChangeException($"{c.Source}: {name} has no field '{f}' (path {path})");
        }
        double o0 = J.Num(oldNode).Value;
        double v = Calc(o0, c.Value);
        var newNode = NumLike(oldNode, v);
        Set(d, path, newNode);
        var toks = Tokens(path);
        var container = toks.Count > 1 ? Get(d, (string)toks[0]) as JsonObject : d;
        var ovr = FixNumOverride(container, okey, c.Value);
        log.Add($"  {name}: {path} {F(o0)} -> {F(J.Num(newNode).Value)}" + OvNote(ovr));
        if (okey == null)
        {
            var left = OverridesOf(container);
            var field = toks.Last() as string;
            if (field != null && left.Any(e => e.Contains(field.TrimStart('_'), StringComparison.OrdinalIgnoreCase)))
                log.Add($"    note: {name} has skirmish overrides {string.Join(" ; ", left)} - check they don't override this");
        }
    }
}
