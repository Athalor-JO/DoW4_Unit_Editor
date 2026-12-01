using System.Text.Json.Nodes;

namespace DoW4UnitEditor.Core;

/// <summary>One raw data object from a bundle (same shape as the Python dump lines).</summary>
public sealed class RawObject
{
    public string Bundle;   // path relative to the game folder
    public long PathId;
    public string Name;
    public JsonObject Data;
}

/// <summary>An editable value: what the game uses in skirmish (V), the base value if a
/// skirmish override differs (Base), and where it lives (Obj = identifier, Path = field path).</summary>
public sealed class Val
{
    public double? V;
    public double? Base;
    public string Obj;
    public string Path;
    public bool HasOverride => Base.HasValue && Base != V;
    public override string ToString() => V.HasValue ? Fmt(V.Value) : "-";
    public static string Fmt(double d) => Math.Abs(d - Math.Round(d)) < 1e-6 ? Math.Round(d).ToString("0") : d.ToString("0.###");
}

public sealed class CostVal
{
    public Dictionary<string, double> V = new();
    public Dictionary<string, double> Base;
    public string Obj;
    public string Path;
    public bool HasOverride => Base != null && !Same(Base, V);
    static bool Same(Dictionary<string, double> a, Dictionary<string, double> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var x) && x.Equals(kv.Value));
    public override string ToString() =>
        V.Count == 0 ? "-" : string.Join(", ", V.Where(kv => kv.Value != 0 || V.Count == 1).Select(kv => $"{Val.Fmt(kv.Value)} {Res.Label(kv.Key)}"));
}

public static class Res
{
    public static readonly Dictionary<int, string> ByType = new()
    {
        [0] = "req", [1] = "power", [3] = "waaagh", [4] = "noosphere", [5] = "dominion",
    };
    public static string Key(int t) => ByType.TryGetValue(t, out var k) ? k : $"res{t}";
    public static string Label(string key) => key switch
    {
        "req" => "Requisition", "power" => "Power", "waaagh" => "WAAAGH! (needed)",
        "noosphere" => "Noosphere", "dominion" => "Dominion", _ => key,
    };
}

public sealed class Weapon
{
    public string Id;
    public Val Damage, Ap, Blast, MaxRange, Cooldown;
    public bool PerMinute, Melee;
    public double? BlastRadius;
}

public sealed class Member
{
    public string Id;
    public string Kind;           // "model" or "vehicle"
    public int Amount;
    public string AmountObj, AmountPath;
    public bool Missing;
    public Val Health, Speed, ArmourOfContempt;
    public List<Weapon> Weapons = new();
}

public sealed class Veterancy
{
    public string Id;
    public List<int> Xp = new();
    public List<VetBuff> Buffs = new();
}

public sealed class VetBuff
{
    public string Name;
    public List<double> PerLevel = new();
    public string Obj, Path;
    public string Class;     // stat class, e.g. AllDamageBuffComponentData
    public bool Absolute;    // flat value instead of a fraction
}

public sealed class BuildOption
{
    public string Building;
    public CostVal Cost;
    public Val Time;
}

public sealed class Upgrade
{
    public string Id, Name, Slot;
    public CostVal Cost;
    public Val Time;
    public List<string> Effects = new();
    public bool Preinstalled;
    public List<string> OfferedBy = new();
}

public sealed class Unit
{
    public string Id, Name, Variant, BaseUnit;
    public bool Playable;
    public Val Armor, Invuln, Vision, Range, Upkeep, RetreatTime, NoosphereLevel;
    public List<Member> Squad = new();
    public Veterancy Veterancy, VeterancyCampaign;
    /// <summary>Reinforcement / repair ability (shared by many units).</summary>
    public string ReinforceAbility;
    /// <summary>infantry, vehicles or heroes (heroes: "uniq" units and units with a hero reinforcement).</summary>
    public string Category = "infantry";
    public Val ReinforceInterval, ReinforceCost, ReinforceAid;
    public List<BuildOption> Build = new();
    public List<Upgrade> Wargear = new();
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name.Replace("[Base] ", "");
}

public sealed class Building
{
    public string Id, Name;
    public CostVal Cost;
    public Val Health;
    public double? Armor;
    public List<string> Units = new(), Research = new(), Upgrades = new();
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;
}

public sealed class Research
{
    public string Id, Name, Requires;
    public CostVal Cost;
    public Val Time, NoosphereLevel;
    public List<string> OfferedBy = new(), Effects = new();
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;
}

public sealed class Faction
{
    public string Key, Name;
    public Dictionary<string, Unit> Units = new();
    public Dictionary<string, Building> Buildings = new();
    public Dictionary<string, Research> Research = new();
    public Dictionary<string, Upgrade> Upgrades = new();
}

public sealed class GameData
{
    public string GameVersion;
    public Dictionary<string, Faction> Factions = new();
    public List<RawObject> Objects = new();
}
