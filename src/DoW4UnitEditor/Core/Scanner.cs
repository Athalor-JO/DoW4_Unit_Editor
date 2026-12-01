using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Reads the game's asset bundles and extracts the gameplay data objects (C# port of tools/dow4_dump.py).
/// Read-only: nothing in the game folder is changed.
/// </summary>
public sealed class Scanner
{
    static readonly string[] Prefixes =
    {
        "unit_", "vet_", "res_", "upg_", "buff_", "wpn_", "weapon_", "bdg_", "abi_",
        "con_", "md_", "skl_", "strat_", "tls_", "crsd_", "battle_slot_", "item_",
        "wargear_", "squad_", "model_", "veh_", "vehicle_", "ord_",
    };
    static readonly Regex NameRx = new("(cost|upgrade|research|veteran|wargear|config|balance)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public long MaxBundleBytes { get; set; } = (long)(1.5 * 1024 * 1024 * 1024);

    public static bool Wanted(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var low = name.ToLowerInvariant();
        return Prefixes.Any(low.StartsWith) || NameRx.IsMatch(name);
    }

    public sealed class Result
    {
        public List<RawObject> Objects = new();
        public List<string> Skipped = new();
        public List<string> Errors = new();
    }

    /// <param name="originalPath">maps a bundle (relative path) to the file to read - the backup if the bundle is modded,
    /// so the scan always sees the original values</param>
    public Result Scan(string gameFolder, Func<string, string> originalPath, IProgress<(int done, int total, string current)> progress, CancellationToken ct)
    {
        var res = new Result();
        // our own backups are skipped in case the editor was put inside the game folder
        var backupRoot = Path.GetFullPath(ModManager.BackupRoot).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var bundles = Directory.EnumerateFiles(gameFolder, "*.bundle", SearchOption.AllDirectories)
            .Where(p => !Path.GetFullPath(p).StartsWith(backupRoot, StringComparison.OrdinalIgnoreCase))
            .Select(p => new FileInfo(p)).OrderBy(f => f.Length).ToList();
        var todo = bundles.Where(f => f.Length <= MaxBundleBytes).ToList();
        res.Skipped.AddRange(bundles.Where(f => f.Length > MaxBundleBytes).Select(f => Path.GetRelativePath(gameFolder, f.FullName)));

        for (int i = 0; i < todo.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(gameFolder, todo[i].FullName);
            progress?.Report((i, todo.Count, rel));
            var am = new AssetsManager();
            try
            {
                var bun = am.LoadBundleFile(originalPath?.Invoke(rel) ?? todo[i].FullName, true);
                int dirCount = bun.file.BlockAndDirInfo.DirectoryInfos.Count();
                for (int d = 0; d < dirCount; d++)
                {
                    if (!bun.file.IsAssetsFile(d)) continue;
                    var inst = am.LoadAssetsFileFromBundle(bun, d, false);
                    foreach (var info in inst.file.GetAssetsOfType(AssetClassID.MonoBehaviour))
                    {
                        try
                        {
                            var bf = am.GetBaseField(inst, info);
                            var name = bf["m_Name"].IsDummy ? null : bf["m_Name"].AsString;
                            if (!Wanted(name)) continue;
                            res.Objects.Add(new RawObject
                            {
                                Bundle = rel,
                                PathId = info.PathId,
                                Name = name,
                                Data = (JsonObject)ToNode(bf),
                            });
                        }
                        catch (Exception e)
                        {
                            if (res.Errors.Count < 500) res.Errors.Add($"{rel} #{info.PathId}: {e.Message}");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                res.Errors.Add($"{rel}: {e.Message}");
            }
            finally
            {
                am.UnloadAll(true);
            }
        }
        progress?.Report((todo.Count, todo.Count, "done"));
        return res;
    }

    /// <summary>Converts an AssetsTools field tree into JSON with the same shape UnityPy produces.</summary>
    public static JsonNode ToNode(AssetTypeValueField f)
    {
        var t = f.TemplateField;
        var vt = t.ValueType;

        if (vt == AssetValueType.String)
            return JsonValue.Create(f.AsString);

        if (vt == AssetValueType.ManagedReferencesRegistry)
        {
            var reg = f.Value.AsManagedReferencesRegistry;
            var ids = new JsonArray();
            if (reg?.references != null)
            {
                foreach (var r in reg.references)
                {
                    ids.Add(new JsonObject
                    {
                        ["rid"] = r.rid,
                        ["type"] = new JsonObject
                        {
                            ["class"] = r.type?.ClassName,
                            ["ns"] = r.type?.Namespace,
                            ["asm"] = r.type?.AsmName,
                        },
                        ["data"] = r.data == null || r.data.IsDummy ? new JsonObject() : ToNode(r.data),
                    });
                }
            }
            return new JsonObject { ["version"] = reg?.version ?? 0, ["RefIds"] = ids };
        }

        if (t.IsArray)
        {
            if (vt == AssetValueType.ByteArray) return null;
            var arr = new JsonArray();
            foreach (var c in f.Children) arr.Add(ToNode(c));
            return arr;
        }

        if (f.Children == null || f.Children.Count == 0)
        {
            if (f.Value == null) return new JsonObject();
            return vt switch
            {
                AssetValueType.Bool => JsonValue.Create(f.AsBool ? 1 : 0),
                AssetValueType.Int8 or AssetValueType.Int16 or AssetValueType.Int32 => JsonValue.Create(f.AsInt),
                AssetValueType.UInt8 or AssetValueType.UInt16 or AssetValueType.UInt32 => JsonValue.Create((long)f.AsUInt),
                AssetValueType.Int64 => JsonValue.Create(f.AsLong),
                AssetValueType.UInt64 => JsonValue.Create((decimal)f.AsULong),
                AssetValueType.Float => Num(f.AsFloat),
                AssetValueType.Double => Num(f.AsDouble),
                _ => null,
            };
        }

        // vector<T> is stored as { Array: [...] } -> flatten like UnityPy does
        if (f.Children.Count == 1 && f.Children[0].TemplateField.IsArray && f.Children[0].FieldName == "Array")
            return ToNode(f.Children[0]);

        var obj = new JsonObject();
        foreach (var c in f.Children)
            obj[c.FieldName] = ToNode(c);
        return obj;
    }

    static JsonNode Num(double d) => double.IsNaN(d) || double.IsInfinity(d) ? null : JsonValue.Create(d);
}
