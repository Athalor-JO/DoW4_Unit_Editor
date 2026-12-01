using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Writes modified data objects back into an asset bundle.
/// Only values are changed - the structure (fields, array lengths) must stay identical.
/// </summary>
public static class BundleWriter
{
    /// <summary>
    /// Reads <paramref name="sourceBundle"/> (the original), replaces the given objects' values
    /// and writes the result to <paramref name="targetBundle"/> (LZ4 compressed).
    /// Returns the number of changed values.
    /// </summary>
    public static int Write(string sourceBundle, string targetBundle, IReadOnlyDictionary<long, JsonObject> objects)
    {
        var am = new AssetsManager();
        int changed = 0;
        var tmpRaw = targetBundle + ".raw.tmp";
        var tmpPacked = targetBundle + ".tmp";
        try
        {
            var bun = am.LoadBundleFile(sourceBundle, true);
            var found = new HashSet<long>();
            var dirs = bun.file.BlockAndDirInfo.DirectoryInfos;
            int dirCount = dirs.Count();
            for (int d = 0; d < dirCount; d++)
            {
                if (!bun.file.IsAssetsFile(d)) continue;
                var inst = am.LoadAssetsFileFromBundle(bun, d, false);
                bool dirty = false;
                foreach (var info in inst.file.GetAssetsOfType(AssetClassID.MonoBehaviour))
                {
                    if (!objects.TryGetValue(info.PathId, out var data)) continue;
                    var bf = am.GetBaseField(inst, info);
                    int n = ApplyValues(bf, data, "");
                    found.Add(info.PathId);
                    if (n > 0)
                    {
                        info.SetNewData(bf);
                        changed += n;
                        dirty = true;
                    }
                }
                if (dirty) dirs.ElementAt(d).SetNewData(inst.file);
            }
            var missing = objects.Keys.Where(k => !found.Contains(k)).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException($"{missing.Count} object(s) not found in {Path.GetFileName(sourceBundle)} – the game data may have changed, please rescan.");

            // 1) write uncompressed
            using (var w = new AssetsFileWriter(tmpRaw))
                bun.file.Write(w);
            am.UnloadAll(true);

            // 2) compress (LZ4) so the file stays close to its original size
            try
            {
                var raw = new AssetBundleFile();
                using (var r = new AssetsFileReader(File.OpenRead(tmpRaw)))
                {
                    raw.Read(r);
                    using var w = new AssetsFileWriter(tmpPacked);
                    raw.Pack(w, AssetBundleCompressionType.LZ4);
                }
                raw.Close();
                File.Delete(tmpRaw);
            }
            catch
            {
                // compression failed: an uncompressed bundle works as well, it is just bigger
                if (File.Exists(tmpPacked)) File.Delete(tmpPacked);
                File.Move(tmpRaw, tmpPacked, true);
            }
            File.Move(tmpPacked, targetBundle, true);
            return changed;
        }
        finally
        {
            am.UnloadAll(true);
            foreach (var t in new[] { tmpRaw, tmpPacked })
                try { if (File.Exists(t)) File.Delete(t); } catch { }
        }
    }

    /// <summary>Walks the field tree and the JSON tree in parallel and copies changed values.</summary>
    static int ApplyValues(AssetTypeValueField f, JsonNode n, string path)
    {
        if (n == null) return 0;
        var t = f.TemplateField;
        var vt = t.ValueType;

        if (vt == AssetValueType.String)
        {
            var s = J.Str(n);
            if (s != null && s != f.AsString) { f.AsString = s; return 1; }
            return 0;
        }

        if (vt == AssetValueType.ManagedReferencesRegistry)
        {
            var reg = f.Value.AsManagedReferencesRegistry;
            var ids = (n as JsonObject)?["RefIds"] as JsonArray;
            if (reg?.references == null || ids == null) return 0;
            if (ids.Count != reg.references.Count) throw new InvalidOperationException($"{path}: reference count changed");
            int c = 0;
            for (int i = 0; i < ids.Count; i++)
                if (reg.references[i].data != null && !reg.references[i].data.IsDummy)
                    c += ApplyValues(reg.references[i].data, (ids[i] as JsonObject)?["data"], $"{path}.references[{i}]");
            return c;
        }

        if (t.IsArray)
        {
            if (vt == AssetValueType.ByteArray) return 0;
            var arr = n as JsonArray;
            if (arr == null) return 0;
            if (arr.Count != f.Children.Count) throw new InvalidOperationException($"{path}: array length changed ({f.Children.Count} -> {arr.Count})");
            int c = 0;
            for (int i = 0; i < arr.Count; i++) c += ApplyValues(f.Children[i], arr[i], $"{path}[{i}]");
            return c;
        }

        if (f.Children == null || f.Children.Count == 0)
        {
            if (f.Value == null) return 0;
            var num = J.Num(n);
            if (num == null) return 0;
            double v = num.Value;
            switch (vt)
            {
                case AssetValueType.Bool:
                    if (f.AsBool != (v != 0)) { f.AsBool = v != 0; return 1; }
                    return 0;
                case AssetValueType.Int8:
                case AssetValueType.Int16:
                case AssetValueType.Int32:
                    {
                        int iv = (int)Math.Round(v, MidpointRounding.AwayFromZero);
                        if (f.AsInt != iv) { f.AsInt = iv; return 1; }
                        return 0;
                    }
                case AssetValueType.UInt8:
                case AssetValueType.UInt16:
                case AssetValueType.UInt32:
                    {
                        uint uv = (uint)Math.Max(0, Math.Round(v, MidpointRounding.AwayFromZero));
                        if (f.AsUInt != uv) { f.AsUInt = uv; return 1; }
                        return 0;
                    }
                case AssetValueType.Int64:
                    {
                        long lv = J.Long(n) ?? (long)v;
                        if (f.AsLong != lv) { f.AsLong = lv; return 1; }
                        return 0;
                    }
                case AssetValueType.Float:
                    {
                        float fv = (float)v;
                        if (f.AsFloat != fv && !(float.IsNaN(f.AsFloat) && float.IsNaN(fv))) { f.AsFloat = fv; return 1; }
                        return 0;
                    }
                case AssetValueType.Double:
                    if (f.AsDouble != v) { f.AsDouble = v; return 1; }
                    return 0;
                default:
                    return 0;
            }
        }

        if (f.Children.Count == 1 && f.Children[0].TemplateField.IsArray && f.Children[0].FieldName == "Array")
            return ApplyValues(f.Children[0], n, path);

        var obj = n as JsonObject;
        if (obj == null) return 0;
        int sum = 0;
        foreach (var c in f.Children)
            if (obj.TryGetPropertyValue(c.FieldName, out var child))
                sum += ApplyValues(c, child, path + "." + c.FieldName);
        return sum;
    }
}
