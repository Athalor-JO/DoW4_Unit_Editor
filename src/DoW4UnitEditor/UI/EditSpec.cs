using System.Globalization;
using DoW4UnitEditor.Core;

namespace DoW4UnitEditor.UI;

/// <summary>Describes an editable value in the detail grid and how it maps to a change line.</summary>
public sealed class EditSpec
{
    public string Target;      // identifier, or "build:<unit>"
    public string Field;       // shortcut / resource name / path / "<Buff>/level"
    public double Original;    // original raw value
    public double Current;     // value after the current change list
    public double Scale = 1;   // display = raw * Scale (e.g. 100 for percent)
    public bool Integer;
    public string Suffix = ""; // shown after the number, e.g. "%"
    public bool PercentSpec;   // write the change as "<n>%" (veterancy buffs)
    public bool GroupPercent;  // faction-wide: raw = relative change (0.1 = +10 %), written as "x1.1"

    public bool Changed => Math.Abs(Current - Original) > 1e-9;

    public string Display(double raw) =>
        GroupPercent ? (raw > 0 ? "+" : "") + Val.Fmt(Math.Round(raw * 100, 2)) + " %" : Val.Fmt(raw * Scale) + Suffix;

    public string Key => new Change { Target = Target, Field = Field }.Key;

    /// <summary>Parses user input (display units) into a raw value. Accepts "12", "12.5", "12,5", "15%".</summary>
    public bool TryParse(string input, out double raw)
    {
        raw = 0;
        var s = (input ?? "").Trim().TrimEnd('%').Trim().Replace(',', '.').Replace(" ", "");
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var shown) || !double.IsFinite(shown)) return false;
        if (GroupPercent) { raw = shown / 100; return raw > -1; }
        raw = shown / Scale;
        if (Integer) raw = Math.Round(raw, MidpointRounding.AwayFromZero);
        return true;
    }

    public Change ToChange(double raw)
    {
        if (GroupPercent)
            return new Change { Target = Target, Field = Field, Value = "x" + (1 + raw).ToString("0.######", CultureInfo.InvariantCulture) };
        string v = PercentSpec
            ? (raw * 100).ToString("0.####", CultureInfo.InvariantCulture) + "%"
            : raw.ToString(Integer ? "0" : "0.######", CultureInfo.InvariantCulture);
        return new Change { Target = Target, Field = Field, Value = v };
    }
}
