using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Backups of original bundles, apply and restore.
///
/// Rules:
///  * Every game folder has its own backup folder: backup\&lt;folder name&gt;-&lt;hash of the path&gt;\
///    (next to the exe), so switching between two game copies never mixes their originals.
///  * Before a bundle is modified the first time, the original is copied there.
///  * Every apply builds the modified bundle from that original, so applying twice is safe and a
///    change removed from the list really disappears.
///  * Checksums detect a game patch: if Steam replaced a bundle (it is neither the original nor
///    what we wrote), the old backup is outdated and is replaced by the new file.
///  * The state file is written atomically. If it is damaged, nothing is written until the user
///    has repaired the game files – a modded file must never become the "original".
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

    /// <summary>Root of all backup folders (one sub folder per game folder).</summary>
    public static string BackupRoot => Path.Combine(AppSettings.AppFolder, "backup");

    readonly string gameFolder;
    readonly string gameRoot;      // full path with trailing separator, for path checks
    public string BackupFolder { get; }
    string StatePath => Path.Combine(BackupFolder, "applied.json");
    public State Current { get; private set; }

    /// <summary>Set when the state file could not be read; apply and restore are blocked then.</summary>
    public string StateError { get; private set; }

    public ModManager(string gameFolder)
    {
        this.gameFolder = Path.GetFullPath(gameFolder).TrimEnd('\\', '/');
        gameRoot = this.gameFolder + Path.DirectorySeparatorChar;
        BackupFolder = Path.Combine(BackupRoot, FolderKey(this.gameFolder));
        try { MigrateLegacyBackup(); }
        catch (Exception ex)
        {
            StateError = $"The backups of version 1.0.0 could not be moved to {BackupFolder}: {ex.Message}\n" +
                         "Close other programs using these files and restart the editor.";
        }
        Current = LoadState();
    }

    public bool ModsActive => Current.Bundles.Count > 0;

    /// <summary>Readable, unique folder name for a game folder: "DawnOfWar4-1a2b3c4d".</summary>
    static string FolderKey(string folder)
    {
        var name = new string(Path.GetFileName(folder).Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        if (name.Length == 0) name = "game";
        if (name.Length > 40) name = name[..40];
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant()));
        return name + "-" + Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
    }

    /// <summary>
    /// Up to 1.0.0 all backups lived directly in backup\ (one game folder only). If they belong to
    /// this game folder, move them into its own backup folder.
    /// </summary>
    void MigrateLegacyBackup()
    {
        var legacyState = Path.Combine(BackupRoot, "applied.json");
        if (!File.Exists(legacyState) || File.Exists(StatePath)) return;
        State s;
        try { s = JsonSerializer.Deserialize<State>(File.ReadAllText(legacyState)); }
        catch { return; }   // damaged: leave it alone, the user can still repair via Steam
        if (s?.GameFolder == null) return;
        if (!string.Equals(Path.GetFullPath(s.GameFolder).TrimEnd('\\', '/'), gameFolder, StringComparison.OrdinalIgnoreCase)) return;

        Directory.CreateDirectory(BackupFolder);
        foreach (var e in s.Bundles)
        {
            if (!IsSafeRelative(e.Bundle)) continue;
            var from = Path.Combine(BackupRoot, e.Bundle);
            var to = Path.Combine(BackupFolder, e.Bundle);
            if (!File.Exists(from)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to, false);
        }
        File.Move(legacyState, StatePath, false);
    }

    State LoadState()
    {
        if (!File.Exists(StatePath)) return new State { GameFolder = gameFolder };
        try
        {
            var s = JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath));
            if (s == null) throw new InvalidDataException("empty file");
            s.Bundles ??= new();
            var bad = s.Bundles.FirstOrDefault(e => !IsSafeRelative(e.Bundle));
            if (bad != null) throw new InvalidDataException("invalid bundle path: " + bad.Bundle);
            s.GameFolder = gameFolder;
            return s;
        }
        catch (Exception ex)
        {
            StateError ??= $"The backup state file is damaged ({ex.Message}):\n{StatePath}\n\n" +
                         "To be safe nothing is written. Repair the game files (Steam → Properties → Installed Files → " +
                         "Verify integrity), then delete the folder\n" + BackupFolder;
            return new State { GameFolder = gameFolder };
        }
    }

    void ThrowIfStateBroken()
    {
        if (StateError != null) throw new InvalidOperationException(StateError);
    }

    void SaveState()
    {
        Directory.CreateDirectory(BackupFolder);
        var tmp = StatePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, StatePath, true);
    }

    static string Hash(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    /// <summary>A bundle path must be relative, stay inside its folder and name a .bundle file.</summary>
    static bool IsSafeRelative(string rel) =>
        !string.IsNullOrWhiteSpace(rel) && !Path.IsPathRooted(rel)
        && rel.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase)
        && !rel.Replace('/', '\\').Split('\\').Any(p => p == ".." || p == ".");

    static string Inside(string root, string rel)
    {
        if (!IsSafeRelative(rel)) throw new InvalidOperationException("Invalid bundle path: " + rel);
        var full = Path.GetFullPath(Path.Combine(root, rel));
        var r = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(r, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Invalid bundle path: " + rel);
        return full;
    }

    string GamePath(string rel) => Inside(gameRoot, rel);
    string BackupPath(string rel) => Inside(BackupFolder, rel);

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
        if (e != null && e.WrittenHash != null && Hash(game) == e.WrittenHash)
            // recorded as modded, but the backup file is gone: the game file is not an original
            throw new InvalidOperationException(
                $"The backup of {rel} is missing and the game file is still the modded one.\n" +
                "Repair the game files (Steam → Verify integrity), then apply again.");
        if (e == null && File.Exists(bak) && Hash(bak) != Hash(game))
            // a backup without a state entry: the state was lost, the game file may be modded
            throw new InvalidOperationException(
                $"Found an old backup of {rel} that differs from the game file, but no record of it.\n" +
                "To be safe nothing is written. Repair the game files (Steam → Verify integrity), then delete the folder\n" + BackupFolder);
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

    /// <summary>Fails early if a game file is locked (game still running), before anything is written.</summary>
    void EnsureWritable(IEnumerable<string> rels)
    {
        foreach (var rel in rels)
        {
            var p = GamePath(rel);
            if (!File.Exists(p)) continue;
            try { using var _ = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { throw new IOException($"{rel} is in use. Close Dawn of War IV and try again."); }
            catch (UnauthorizedAccessException) { throw new IOException($"{rel} is read-only or access is denied."); }
        }
    }

    /// <summary>
    /// Writes the modified objects into the game. Bundles modified earlier but not part of this
    /// change set are restored. Throws on error; already written bundles stay written (restore undoes them).
    /// </summary>
    public List<string> Apply(ChangeEngine.Result result, string gameVersion, string profileName, IProgress<string> progress)
    {
        ThrowIfStateBroken();
        var log = new List<string>();
        var byBundle = result.Modified.GroupBy(kv => kv.Key.Bundle, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<long, JsonObject>)g.ToDictionary(kv => kv.Key.PathId, kv => kv.Value.Data), StringComparer.OrdinalIgnoreCase);

        foreach (var rel in byBundle.Keys)
            if (!File.Exists(GamePath(rel))) throw new FileNotFoundException("Bundle missing in game folder: " + rel);
        EnsureWritable(byBundle.Keys.Concat(Current.Bundles.Select(e => e.Bundle)));

        // 1) bundles from an earlier apply that are no longer changed -> restore
        foreach (var e in Current.Bundles.ToList())
        {
            if (byBundle.ContainsKey(e.Bundle)) continue;
            progress?.Report("Restoring " + e.Bundle);
            RestoreOne(e, log);
            SaveState();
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
            SaveState();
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
        ThrowIfStateBroken();
        EnsureWritable(Current.Bundles.Select(e => e.Bundle));
        var log = new List<string>();
        foreach (var e in Current.Bundles.ToList())
        {
            progress?.Report("Restoring " + e.Bundle);
            RestoreOne(e, log);
            SaveState();
        }
        Current.Profile = null;
        SaveState();
        return log;
    }
}
