using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DoW4UnitEditor.Core;

/// <summary>Finds the Dawn of War IV folder in the Steam libraries (read-only: registry + libraryfolders.vdf).</summary>
public static class SteamLocator
{
    static readonly string[] GameFolderNames = { "DawnOfWar4", "Dawn of War IV", "Warhammer 40,000 Dawn of War IV" };

    public static string FindGameFolder()
    {
        try
        {
            foreach (var lib in Libraries())
                foreach (var name in GameFolderNames)
                {
                    var p = Path.Combine(lib, "steamapps", "common", name);
                    if (AppSettings.LooksLikeGameFolder(p)) return p;
                }
        }
        catch { /* no Steam or no access: the user picks the folder */ }
        return null;
    }

    static IEnumerable<string> Libraries()
    {
        var roots = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var (hive, key) in new[] { (Registry.CurrentUser, @"Software\Valve\Steam"), (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam") })
            {
                using var k = hive.OpenSubKey(key);
                var v = (k?.GetValue("SteamPath") ?? k?.GetValue("InstallPath")) as string;
                if (!string.IsNullOrEmpty(v)) roots.Add(v.Replace('/', '\\'));
            }
        }
        roots.Add(@"C:\Program Files (x86)\Steam");
        var libs = new List<string>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            libs.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        return libs.Distinct(StringComparer.OrdinalIgnoreCase);
    }
}
