using System.Text.Json.Nodes;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Adding and removing veterancy effects (LevelBuffs).
/// A LevelBuff is { BuffName, BuffComponents: [ {rid: BuffComponentData}, {rid: &lt;Stat&gt;BuffComponentData} ], ModifiersPerLevel[] }.
/// The stat class decides what is buffed; the class has no own fields.
/// Adding one = new LevelBuffs element + new managed reference. If the bundle does not know the
/// stat class yet, BundleWriter copies its type description from a donor bundle (Result.TypeDonors).
/// </summary>
public static class VetEffects
{
    public sealed record Effect(string Key, string Class, string Modifier, string Label)
    {
        /// <summary>Shown in the faction-wide view.</summary>
        public bool Common => Key is "DMG" or "HP" or "ARMOR" or "AP" or "INVULN" or "FIRERATE" or "SPEED";
        public bool Absolute => Modifier == "AbsoluteModifier";
    }

    /// <summary>Known effects. Modifier = which field of ModifiersPerLevel is used
    /// (relative = fraction, 0.05 = +5 %; absolute = flat value).</summary>
    public static readonly List<Effect> All = new()
    {
        new("DMG",      "AllDamageBuffComponentData",                "RelativeModifier", "Damage (all weapons)"),
        new("HP",       "MaxHealthBuffComponentData",                "RelativeModifier", "Max health"),
        new("ARMOR",    "ArmorBuffComponentData",                    "AbsoluteModifier", "Armor (flat)"),
        new("AP",       "ArmorPenetrationBuffComponentData",         "AbsoluteModifier", "Armor penetration (flat)"),
        new("INVULN",   "InvulnerabilitySaveBuffComponentData",      "AbsoluteModifier", "Invulnerable save (flat, 0.1 = 10 %)"),
        new("FIRERATE", "FiringRateBuffComponentData",               "RelativeModifier", "Firing rate"),
        new("ACCURACY", "AccuracyMultiplierBuffComponentData",       "RelativeModifier", "Accuracy"),
        new("RANGE",    "MaxRangeBuffComponentData",                 "RelativeModifier", "Max weapon range"),
        new("VISION",   "VisionRangeBuffComponentData",              "RelativeModifier", "Vision range"),
        new("SPEED",    "MotionSpeedBuffComponentData",              "RelativeModifier", "Movement speed"),
        new("COOLDOWN", "MaxCooldownBuffComponentData",              "RelativeModifier", "Ability cooldown (negative = faster)"),
        new("DMGTAKEN", "IncomingDamageMultiplierBuffComponentData", "RelativeModifier", "Damage taken (negative = less)"),
        new("HEALING",  "HealingReceivedMultiplierBuffComponentData","RelativeModifier", "Healing received"),
    };

    public static Effect Find(string key) =>
        All.FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase)
                             || e.Class.Equals(key, StringComparison.OrdinalIgnoreCase)
                             || e.Class.Equals(key + "BuffComponentData", StringComparison.OrdinalIgnoreCase));

    public static Effect ByClass(string cls) => All.FirstOrDefault(e => e.Class == cls);

    /// <summary>Where each managed-reference class is defined: type {class, ns, asm}, a data template
    /// and a bundle that contains it (preferring small vet bundles).</summary>
    public sealed class TypeIndex
    {
        public readonly Dictionary<string, (JsonObject Type, JsonNode Data, string Bundle)> ByClass = new();
        public readonly Dictionary<string, HashSet<string>> ClassesInBundle = new(StringComparer.OrdinalIgnoreCase);

        public TypeIndex(IEnumerable<RawObject> objs)
        {
            foreach (var o in objs)
            {
                if (o.Name.StartsWith("vet_")) vetBundles.Add(o.Bundle);
                var set = ClassesInBundle.TryGetValue(o.Bundle, out var s) ? s : ClassesInBundle[o.Bundle] = new();
                foreach (var r in Linker.Refs(o.Data))
                {
                    var cls = Linker.ClassOf(r);
                    if (string.IsNullOrEmpty(cls)) continue;
                    set.Add(cls);
                    bool prefer = o.Name.StartsWith("vet_");
                    if (!ByClass.TryGetValue(cls, out var have) || (prefer && !vetBundles.Contains(have.Bundle)))
                        ByClass[cls] = ((JsonObject)r["type"].DeepClone(), r["data"]?.DeepClone(), o.Bundle);
                }
            }
        }
        readonly HashSet<string> vetBundles = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Stable new rid for (object, class), so repeated applies produce identical files.</summary>
    static long NewRid(string obj, string cls, HashSet<long> used)
    {
        ulong h = 14695981039346656037UL;
        foreach (var ch in obj + "|" + cls) { h ^= ch; h *= 1099511628211UL; }
        long rid = (long)(h & 0x3FFF_FFFF_FFFF_FFFFUL) | 0x1000_0000_0000_0000L;
        while (used.Contains(rid)) rid++;
        return rid;
    }

    static JsonArray RefIds(JsonObject d) => (d["references"] as JsonObject)?["RefIds"] as JsonArray;

    /// <summary>Finds the LevelBuff whose components contain the given stat class.</summary>
    public static JsonObject FindBuff(JsonObject d, string cls)
    {
        var refs = RefIds(d);
        if (refs == null) return null;
        var byRid = refs.OfType<JsonObject>().ToDictionary(r => J.Long(r["rid"]) ?? 0, r => Linker.ClassOf(r));
        return J.Arr(d["LevelBuffs"]).OfType<JsonObject>().FirstOrDefault(b =>
            J.Arr(b["BuffComponents"]).Any(c => byRid.TryGetValue(J.Long(c?["rid"]) ?? 0, out var k) && k == cls));
    }

    /// <summary>First-level value of the effect in a vet object (0 if it does not have it).</summary>
    public static double FirstLevel(JsonObject d, Effect e)
    {
        var b = FindBuff(d, e.Class);
        var m = J.Arr(b?["ModifiersPerLevel"]).OfType<JsonObject>().FirstOrDefault();
        if (m == null) return 0;
        foreach (var k in new[] { e.Modifier, "RelativeModifier", "AbsoluteModifier" })
        {
            var v = J.Num(m[k]) ?? 0;
            if (v != 0) return Math.Round(v, 4);
        }
        return 0;
    }

    /// <summary>Does the bundle of this object know the effect's type already?</summary>
    public static bool BundleKnows(TypeIndex types, string bundle, Effect e) =>
        types.ClassesInBundle.TryGetValue(bundle, out var have) && have.Contains(e.Class);

    /// <summary>Per-level values from a spec: "5%" / "0.05" = step per level (level n gets n*step),
    /// "1,1,2,2,3,3,4,4,5,5" = explicit list.</summary>
    public static List<double> PerLevel(string spec, int levels)
    {
        if (spec.Contains(','))
        {
            var parts = spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Select(p => ChangeEngine.Calc(0, p)).ToList();
            if (parts.Count != levels) throw new ChangeException($"expected {levels} values, got {parts.Count}");
            return parts;
        }
        double step = ChangeEngine.Calc(0, spec);
        return Enumerable.Range(1, levels).Select(i => step * i).ToList();
    }

    /// <summary>Adds the effect, or sets its values if the unit already has it.</summary>
    public static void Add(JsonObject d, string objName, string bundle, Effect e, string spec, TypeIndex types,
                           Dictionary<string, string> donors, List<string> log)
    {
        var buffs = d["LevelBuffs"] as JsonArray ?? throw new ChangeException($"{objName} has no LevelBuffs");
        var refs = RefIds(d) ?? throw new ChangeException($"{objName} has no reference registry");
        int levels = buffs.OfType<JsonObject>().Select(b => J.Arr(b["ModifiersPerLevel"]).Count()).DefaultIfEmpty(0).Max();
        if (levels == 0) levels = J.Arr(d["RequiredExperiencePerLevel"]).Count();
        if (levels == 0) throw new ChangeException($"{objName}: cannot tell the number of levels");
        var vals = PerLevel(spec, levels);

        var existing = FindBuff(d, e.Class);
        if (existing != null)
        {
            var ms = J.Arr(existing["ModifiersPerLevel"]).OfType<JsonObject>().ToList();
            for (int i = 0; i < ms.Count && i < vals.Count; i++)
            {
                foreach (var k in new[] { "AbsoluteModifier", "RelativeModifier", "MultiplicativeModifier" }) ms[i][k] = JsonValue.Create(0.0);
                ms[i][e.Modifier] = JsonValue.Create(vals[i]);
            }
            log.Add($"  {objName}: effect {J.Str(existing["BuffName"])} ({e.Key}) set to [{Fmt(vals)}]");
            return;
        }

        if (vals.All(v => v == 0))
        {
            log.Add($"  {objName}: skipped, has no {e.Key} effect and the new value is 0");
            return;
        }
        if (!types.ByClass.TryGetValue(e.Class, out var t))
            throw new ChangeException($"effect {e.Key}: class {e.Class} does not exist anywhere in the game data");

        var used = refs.OfType<JsonObject>().Select(r => J.Long(r["rid"]) ?? 0).ToHashSet();
        // the shared BuffComponentData every LevelBuff starts with
        long? common = null;
        var byRid = refs.OfType<JsonObject>().ToDictionary(r => J.Long(r["rid"]) ?? 0, r => Linker.ClassOf(r));
        foreach (var b in buffs.OfType<JsonObject>())
            foreach (var c in J.Arr(b["BuffComponents"]))
            {
                var rid = J.Long(c?["rid"]) ?? 0;
                if (common == null && byRid.TryGetValue(rid, out var k) && k == "BuffComponentData") common = rid;
            }
        if (common == null)
        {
            if (!types.ByClass.TryGetValue("BuffComponentData", out var bc)) throw new ChangeException("BuffComponentData type not found");
            common = NewRid(objName, "BuffComponentData", used); used.Add(common.Value);
            refs.Add(new JsonObject { ["rid"] = common.Value, ["type"] = bc.Type.DeepClone(), ["data"] = bc.Data?.DeepClone() ?? new JsonObject { ["EditorDisplayName"] = "" } });
            NoteDonor("BuffComponentData", bundle, bc.Bundle, types, donors);
        }

        long nrid = NewRid(objName, e.Class, used);
        var data = t.Data?.DeepClone() as JsonObject ?? new JsonObject();
        if (data.ContainsKey("EditorDisplayName")) data["EditorDisplayName"] = "";
        refs.Add(new JsonObject { ["rid"] = nrid, ["type"] = t.Type.DeepClone(), ["data"] = data });
        NoteDonor(e.Class, bundle, t.Bundle, types, donors);

        var mods = new JsonArray();
        foreach (var v in vals)
        {
            var m = new JsonObject { ["AbsoluteModifier"] = 0.0, ["RelativeModifier"] = 0.0, ["MultiplicativeModifier"] = 0.0 };
            m[e.Modifier] = v;
            mods.Add(m);
        }
        buffs.Add(new JsonObject
        {
            ["BuffName"] = e.Key,
            ["BuffComponents"] = new JsonArray(new JsonObject { ["rid"] = common.Value }, new JsonObject { ["rid"] = nrid }),
            ["ModifiersPerLevel"] = mods,
        });
        bool foreign = !types.ClassesInBundle.TryGetValue(bundle, out var have) || !have.Contains(e.Class);
        log.Add($"  {objName}: effect {e.Key} added [{Fmt(vals)}]" + (foreign ? $" (type copied from {Path.GetFileName(t.Bundle)})" : ""));
    }

    /// <summary>Removes the effect (LevelBuff + its stat reference if nothing else uses it).</summary>
    public static bool Remove(JsonObject d, string objName, Effect e, List<string> log)
    {
        var buff = FindBuff(d, e.Class);
        if (buff == null) return false;
        var buffs = (JsonArray)d["LevelBuffs"];
        var refs = RefIds(d);
        var byRid = refs.OfType<JsonObject>().ToDictionary(r => J.Long(r["rid"]) ?? 0, r => r);
        var statRids = J.Arr(buff["BuffComponents"]).Select(c => J.Long(c?["rid"]) ?? 0)
            .Where(r => byRid.TryGetValue(r, out var o) && Linker.ClassOf(o) == e.Class).ToList();
        buffs.Remove(buff);
        var stillUsed = buffs.OfType<JsonObject>().SelectMany(b => J.Arr(b["BuffComponents"]).Select(c => J.Long(c?["rid"]) ?? 0)).ToHashSet();
        foreach (var r in statRids)
            if (!stillUsed.Contains(r) && !ReferencedElsewhere(d, r)) refs.Remove(byRid[r]);
        log.Add($"  {objName}: effect {J.Str(buff["BuffName"])} ({e.Key}) removed");
        return true;
    }

    static bool ReferencedElsewhere(JsonObject d, long rid)
    {
        bool found = false;
        void Walk(JsonNode n, bool inRegistry)
        {
            if (found || n == null) return;
            if (n is JsonObject o)
            {
                foreach (var (k, v) in o)
                {
                    if (k == "references" || k == "LevelBuffs") continue;
                    if (k == "rid" && J.Long(v) == rid) { found = true; return; }
                    Walk(v, inRegistry);
                }
            }
            else if (n is JsonArray a) foreach (var x in a) Walk(x, inRegistry);
        }
        Walk(d, false);
        // references may point to each other
        foreach (var r in RefIds(d).OfType<JsonObject>())
            if ((J.Long(r["rid"]) ?? 0) != rid) Walk(r["data"], true);
        return found;
    }

    static void NoteDonor(string cls, string bundle, string donor, TypeIndex types, Dictionary<string, string> donors)
    {
        if (types.ClassesInBundle.TryGetValue(bundle, out var have) && have.Contains(cls)) return;
        donors[cls] = donor;
    }

    /// <summary>Changes the number of veterancy levels (EXPERIMENTAL - the game may cap at 10).
    /// New levels continue the last step: XP grows by the last XP step, every effect by its last step.</summary>
    public static void SetLevels(JsonObject d, string objName, int n, List<string> log)
    {
        if (n < 1 || n > 30) throw new ChangeException($"{objName}: levels must be between 1 and 30");
        int old = J.Arr(d["RequiredExperiencePerLevel"]).Count();
        if (n == old) return;

        static double Next(IList<double> v) => v.Count == 0 ? 0 : v.Count == 1 ? v[0] : v[^1] + (v[^1] - v[^2]);

        void Resize(JsonArray arr, Func<List<double>, JsonNode> make, Func<JsonNode, double> read)
        {
            if (arr == null || arr.Count == 0) return;
            while (arr.Count > n) arr.RemoveAt(arr.Count - 1);
            while (arr.Count < n) arr.Add(make(arr.Select(read).ToList()));
        }

        // XP lists: [{ExperiencePoints}] and _simulationData.RequiredExperiencePerLevel [numbers]
        Resize(d["RequiredExperiencePerLevel"] as JsonArray,
               v => new JsonObject { ["ExperiencePoints"] = (long)Math.Round(Next(v)) },
               x => J.Num(x?["ExperiencePoints"]) ?? 0);
        Resize((d["_simulationData"] as JsonObject)?["RequiredExperiencePerLevel"] as JsonArray,
               v => JsonValue.Create((long)Math.Round(Next(v))),
               x => J.Num(x) ?? 0);
        foreach (var b in J.Arr(d["LevelBuffs"]).OfType<JsonObject>())
        {
            var ms = b["ModifiersPerLevel"] as JsonArray;
            if (ms == null || ms.Count == 0) continue;
            while (ms.Count > n) ms.RemoveAt(ms.Count - 1);
            while (ms.Count < n)
            {
                var m = new JsonObject();
                foreach (var k in new[] { "AbsoluteModifier", "RelativeModifier", "MultiplicativeModifier" })
                    m[k] = Math.Round(Next(ms.Select(x => J.Num(x?[k]) ?? 0).ToList()), 6);
                ms.Add(m);
            }
        }
        var xp = J.Arr(d["RequiredExperiencePerLevel"]).Select(x => Val.Fmt(J.Num(x?["ExperiencePoints"]) ?? 0));
        log.Add($"  {objName}: levels {old} -> {n} (XP continued linearly: {string.Join(", ", xp)})");
    }

    /// <summary>XP for the levels beyond the vanilla count grows by a factor per level:
    /// level n = level n-1 × factor (e.g. 1.2: 400 → 480 → 576).</summary>
    public static void ScaleExtraLevelXp(JsonObject d, string objName, int vanilla, double factor, List<string> log)
    {
        if (factor <= 0) throw new ChangeException($"{objName}: XP factor must be > 0");
        var top = J.Arr(d["RequiredExperiencePerLevel"]).OfType<JsonObject>().ToList();
        if (top.Count <= vanilla) { log.Add($"  {objName}: skipped, no extra levels"); return; }
        for (int i = Math.Max(vanilla, 1); i < top.Count; i++)
            top[i]["ExperiencePoints"] = (long)Math.Round((J.Num(top[i - 1]["ExperiencePoints"]) ?? 0) * factor);
        if ((d["_simulationData"] as JsonObject)?["RequiredExperiencePerLevel"] is JsonArray sim)
            for (int i = Math.Max(vanilla, 1); i < sim.Count; i++)
                sim[i] = (long)Math.Round((J.Num(sim[i - 1]) ?? 0) * factor);
        // final XP of all levels (the "levels" and "xp" lines before show the values before this factor)
        var v = top.Select(x => Val.Fmt(J.Num(x["ExperiencePoints"]) ?? 0)).ToList();
        log.Add($"  {objName}: XP factor ×{Val.Fmt(factor)} from level {vanilla + 1} -> final XP: levels 1–{vanilla}: {string.Join(", ", v.Take(vanilla))} | levels {vanilla + 1}–{v.Count}: {string.Join(", ", v.Skip(vanilla))}");
    }

    const string AddModelClass = "AddDefaultModelToUnitActionConfigData";

    /// <summary>Adds models to the squad on every level-up, using the action the "More Models"
    /// upgrades use (AddDefaultModelToUnitActionConfigData), hooked into the vet file's LevelUpEffects.
    /// amount 0 removes it again.</summary>
    public static void SetModelsPerLevel(JsonObject d, string objName, string bundle, int amount, TypeIndex types,
                                         Dictionary<string, string> donors, List<string> log)
    {
        var refs = RefIds(d) ?? throw new ChangeException($"{objName} has no reference registry");
        long listRid = J.Long(d["LevelUpEffects"]?["rid"]) ?? 0;
        var list = refs.OfType<JsonObject>().FirstOrDefault(r => (J.Long(r["rid"]) ?? -1) == listRid);
        var items = (list?["data"] as JsonObject)?["_list"] as JsonArray
            ?? throw new ChangeException($"{objName} has no LevelUpEffects list");
        var byRid = refs.OfType<JsonObject>().ToDictionary(r => J.Long(r["rid"]) ?? 0, r => r);
        var existing = items.OfType<JsonObject>().Select(x => byRid.GetValueOrDefault(J.Long(x["rid"]) ?? 0))
                            .FirstOrDefault(r => r != null && Linker.ClassOf(r) == AddModelClass);
        if (amount <= 0)
        {
            if (existing == null) return;
            long er = J.Long(existing["rid"]) ?? 0;
            items.Remove(items.OfType<JsonObject>().First(x => J.Long(x["rid"]) == er));
            refs.Remove(existing);
            log.Add($"  {objName}: extra models per level-up removed");
            return;
        }
        if (existing != null)
        {
            existing["data"]["SimulationData"]["Amount"] = amount;
            log.Add($"  {objName}: +{amount} model(s) per level-up");
            return;
        }
        if (!types.ByClass.TryGetValue(AddModelClass, out var t))
            throw new ChangeException($"{AddModelClass} not found in the game data");
        var data = (JsonObject)t.Data.DeepClone();
        if (data["SimulationData"] is JsonObject sd) sd["Amount"] = amount;
        long rid = NewRid(objName, AddModelClass, refs.OfType<JsonObject>().Select(r => J.Long(r["rid"]) ?? 0).ToHashSet());
        var gb = new byte[16];
        BitConverter.GetBytes(rid).CopyTo(gb, 0); BitConverter.GetBytes(~rid).CopyTo(gb, 8);
        data["Id"] = new Guid(gb).ToString();   // stable across applies
        refs.Add(new JsonObject { ["rid"] = rid, ["type"] = t.Type.DeepClone(), ["data"] = data });
        items.Add(new JsonObject { ["rid"] = rid });
        if (!(types.ClassesInBundle.TryGetValue(bundle, out var have) && have.Contains(AddModelClass)))
            donors[AddModelClass] = t.Bundle;
        log.Add($"  {objName}: +{amount} model(s) per level-up (action copied from {Path.GetFileName(t.Bundle)})");
    }

    static string Fmt(List<double> v) => string.Join(", ", v.Select(x => Val.Fmt(Math.Round(x, 4))));
}
