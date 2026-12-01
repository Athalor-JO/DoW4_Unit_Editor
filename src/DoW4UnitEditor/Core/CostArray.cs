using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Cost arrays inside skirmish overrides, e.g.
///   ResourceCostArray|OVERRIDE_KEY_ResourceCost|[{"TypeOfResource":0,"Amount":NaN},{"TypeOfResource":1,"Amount":50.0}]
/// The game writes "NaN" (a quoted string) for "keep the base value"; some tools turn it into a bare NaN,
/// which is not valid JSON. Both are read; "NaN" is written back exactly as the game does.
/// </summary>
public static class CostArray
{
    public static List<(int Type, double Amount)> Parse(string raw)
    {
        var res = new List<(int, double)>();
        var node = JsonNode.Parse(Json.ReplaceBareNaN(raw ?? "[]")) as JsonArray;
        if (node == null) return res;
        foreach (var e in node)
        {
            var t = J.Num(e?["TypeOfResource"]);
            if (t == null) continue;
            res.Add(((int)t.Value, J.Num(e?["Amount"]) ?? double.NaN));
        }
        return res;
    }

    public static string Write(IEnumerable<(int Type, double Amount)> items)
    {
        var sb = new StringBuilder("[");
        bool first = true;
        foreach (var (t, a) in items)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"TypeOfResource\":").Append(t.ToString(CultureInfo.InvariantCulture))
              .Append(",\"Amount\":").Append(Num(a)).Append('}');
        }
        return sb.Append(']').ToString();
    }

    static string Num(double a)
    {
        if (double.IsNaN(a)) return "\"NaN\"";   // the game writes NaN as a quoted string
        var s = a.ToString("0.0###########", CultureInfo.InvariantCulture);
        return s;
    }
}

public static class Json
{
    /// <summary>Replaces NaN / Infinity / -Infinity tokens outside of strings with null (System.Text.Json can't read them).</summary>
    public static string ReplaceBareNaN(string s)
    {
        if (s.IndexOf("NaN", StringComparison.Ordinal) < 0 && s.IndexOf("Infinity", StringComparison.Ordinal) < 0) return s;
        var sb = new StringBuilder(s.Length);
        bool inStr = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (inStr)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < s.Length) { sb.Append(s[++i]); continue; }
                if (c == '"') inStr = false;
                continue;
            }
            if (c == '"') { inStr = true; sb.Append(c); continue; }
            if (Match(s, i, "NaN")) { sb.Append("null"); i += 2; continue; }
            if (Match(s, i, "-Infinity")) { sb.Append("null"); i += 8; continue; }
            if (Match(s, i, "Infinity")) { sb.Append("null"); i += 7; continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    static bool Match(string s, int i, string tok) => string.CompareOrdinal(s, i, tok, 0, tok.Length) == 0;
}
