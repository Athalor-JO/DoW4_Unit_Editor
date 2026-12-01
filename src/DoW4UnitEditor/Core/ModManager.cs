using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Backups of original bundles, apply and restore.
///
/// Rules:
///  * Before a bundle is modified the first time, the original is copied to backup\ (next to the exe).
///  * Every apply builds the modified bundle from that original, so applying twice is safe and a
///    change removed from the list really disappears.
///  * Checksums detect a game patch: if Steam replaced a bundle (it is neither the original nor
///    what we wrote), the old backup is outdated and is replaced by the new file.
/// </summary>
public sealed class ModManager
{
    public sealed class Entry
    {
        public string Bundle { get; set; }        // relative to game folder
        public string OriginalHash { get; set; }
        public string WrittenHash { get; set; }
        public DateTime Applied { get; set; }
    }

    public sealed class State
    {
        public string GameFolder { get; set; }
        public string GameVersion { get; set; }
        public List<Entry> Bundles { get; set; } = new();
        public string Profile { get; set; }
    }

    readonly string gameFolder;
    public static string BackupFolder => Path.Combine(AppSettings.AppFolder, "backup");
    static string StatePath => Path.Combine(BackupFolder, "applied.json");
    public State Current { get; private set; }

    public ModManager(string gameFolder)
    {
        this.gameFolder = gameFolder;
        Current = LoadState();
    }

    public bool ModsActive => Current.Bundles.Count > 0;

    State LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
            {
                var s = JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath));
                if (s != null && string.Equals(s.GameFolder, gameFolder, StringComparison.OrdinalIgnoreCase)) return s;
            }
        }
        catch { }
        return new State { GameFolder = gameFolder };
    }

    void SaveState()
    {
        Directory.CreateDirectory(BackupFolder);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
    }

    static string Hash(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    string GamePath(string rel) => Path.Combine(gameFolder, rel);
    static string BackupPath(string rel) => Path.Combine(BackupFolder, rel);

    /// <summary>Path of the unmodified original of a bundle (backup if we modified it, else the game file).</summary>
    public string OriginalPath(string rel)
    {
        var b = BackupPath(rel);
        var e = Current.Bundles.FirstOrDefault(x => x.Bundle.Equals(rel, StringComparison.OrdinalIgnoreCase));
        return e != null && File.Exists(b) ? b : GamePath(rel);
    }

    /// <summary>Makes sure a valid backup exists. Returns a message if a game patch was detected.</summary>
    string EnsureBackup(string rel)
    {
        var game = GamePath(rel);
        var bak = BackupPath(rel);
        var e = Current.Bundles.FirstOrDefault(x => x.Bundle.Equals(rel, StringComparison.OrdinalIgnoreCase));
        if (e != null && File.Exists(bak))
        {
            var cur = Hash(game);
            if (cur == e.WrittenHash || cur == e.OriginalHash) return null;
            // the game replaced the file (patch / verify): the new file is the new original
            File.Copy(game, bak, true);
            e.OriginalHash = cur;
            e.WrittenHash = null;
            return $"{rel}: game file was replaced since the last apply (patch?) – new original saved.";
        }
        Directory.CreateDirectory(Path.GetDirectoryName(bak)!);
        File.Copy(game, bak, true);
        if (e == null)
        {
            e = new Entry { Bundle = rel };
            Current.Bundles.Add(e);
        }
        e.OriginalHash = Hash(bak);
        return null;
    }

    /// <summary>
    /// Writes the modified objects into the game. Bundles modified earlier but not part of this
    /// change set are restored. Throws on error; already written bundles stay written (restore undoes them).
    /// </summary>
    public List<string> Apply(ChangeEngine.Result result, string gameVersion, string profileName, IProgress<string> progress)
    {
        var log = new List<string>();
        var byBundle = result.Modified.GroupBy(kv => kv.Key.Bundle, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<long, JsonObject>)g.ToDictionary(kv => kv.Key.PathId, kv => kv.Value.Data), StringComparer.OrdinalIgnoreCase);

        foreach (var rel in byBundle.Keys)
            if (!File.Exists(GamePath(rel))) throw new FileNotFoundException("Bundle missing in game folder: " + rel);

        // 1) bundles from an earlier apply that are no longer changed -> restore
        foreach (var e in Current.Bundles.ToList())
        {
            if (byBundle.ContainsKey(e.Bundle)) continue;
            progress?.Report("Restoring " + e.Bundle);
            RestoreOne(e, log);
        }

        // 2) write changed bundles from their originals
        int i = 0;
        foreach (var (rel, objs) in byBundle)
        {
            progress?.Report($"Writing {++i}/{byBundle.Count}: {rel}");
            var msg = EnsureBackup(rel);
            if (msg != null) log.Add(msg);
            SaveState();
            int n = BundleWriter.Write(BackupPath(rel), GamePath(rel), objs,
                cls => result.TypeDonors.TryGetValue(cls, out var donor) ? OriginalPath(donor) : null, log);
            var e = Current.Bundles.First(x => x.Bundle.Equals(rel, StringComparison.OrdinalIgnoreCase));
            e.WrittenHash = Hash(GamePath(rel));
            e.Applied = DateTime.Now;
            log.Add($"{rel}: {objs.Count} object(s), {n} value(s) written");
        }
        Current.GameVersion = gameVersion;
        Current.Profile = profileName;
        SaveState();
        return log;
    }

    void RestoreOne(Entry e, List<string> log)
    {
        var bak = BackupPath(e.Bundle);
        var game = GamePath(e.Bundle);
        if (File.Exists(bak))
        {
            var cur = File.Exists(game) ? Hash(game) : null;
            if (cur != null && cur != e.WrittenHash && e.WrittenHash != null && cur != e.OriginalHash)
                log.Add($"{e.Bundle}: game file was replaced by the game itself – kept the game's version.");
            else
            {
                File.Copy(bak, game, true);
                log.Add($"{e.Bundle}: original restored");
            }
            File.Delete(bak);
        }
        Current.Bundles.Remove(e);
    }

    public List<string> RestoreAll(IProgress<string> progress)
    {
        var log = new List<string>();
        foreach (var e in Current.Bundles.ToList())
        {
            progress?.Report("Restoring " + e.Bundle);
            RestoreOne(e, log);
        }
        Current.Profile = null;
        SaveState();
        return log;
    }
}
