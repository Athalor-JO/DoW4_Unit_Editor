using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Writes modified data objects back into an asset bundle.
/// Values are copied from the JSON. Structure changes are only allowed for veterancy effects:
/// LevelBuffs arrays may grow/shrink and managed references may be added/removed. A reference
/// class the bundle does not know yet is imported from a donor bundle (type tree copy).
/// </summary>
public static class BundleWriter
{
    /// <summary>
    /// Reads <paramref name="sourceBundle"/> (the original), replaces the given objects' values
    /// and writes the result to <paramref name="targetBundle"/> (LZ4 compressed).
    /// Returns the number of changed values.
    /// </summary>
    public static int Write(string sourceBundle, string targetBundle, IReadOnlyDictionary<long, JsonObject> objects,
                            Func<string, string> donorFor = null, List<string> log = null)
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
                var ctx = new Ctx { Am = am, Inst = inst, RefMan = am.GetRefTypeManager(inst), DonorFor = donorFor, Log = log };
                bool dirty = false;
                foreach (var info in inst.file.GetAssetsOfType(AssetClassID.MonoBehaviour))
                {
                    if (!objects.TryGetValue(info.PathId, out var data)) continue;
                    var bf = am.GetBaseField(inst, info);
                    ctx.Info = info;
                    int n = ApplyValues(ctx, bf, data, "");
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

    /// <summary>Rounds a value for an integer field and limits it to the field's range (an unchecked cast
    /// would silently wrap around, e.g. 1e10 -> int.MinValue). A NaN is an error.</summary>
    static double ToRange(Ctx ctx, double v, double min, double max, string path)
    {
        if (double.IsNaN(v)) throw new InvalidOperationException($"{path}: not a number");
        var r = Math.Round(v, MidpointRounding.AwayFromZero);
        if (r >= min && r <= max) return r;
        var c = Math.Clamp(r, min, max);
        ctx.Log?.Add($"  {path}: {r:G6} is out of range for this field, written as {c:G6}");
        return c;
    }

    /// <summary>Walks the field tree and the JSON tree in parallel and copies changed values.</summary>
    sealed class Ctx
    {
        public AssetsManager Am;
        public AssetsFileInstance Inst;
        public AssetFileInfo Info;
        public RefTypeManager RefMan;
        public Func<string, string> DonorFor;
        public List<string> Log;
        public Dictionary<AssetTypeReference, AssetTypeTemplateField> Imported = new();
    }

    static int ApplyValues(Ctx ctx, AssetTypeValueField f, JsonNode n, string path)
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
            if (reg.version < 2)
            {
                if (ids.Count != reg.references.Count) throw new InvalidOperationException($"{path}: reference count changed");
                int c1 = 0;
                for (int i = 0; i < ids.Count; i++)
                    if (reg.references[i].data != null && !reg.references[i].data.IsDummy)
                        c1 += ApplyValues(ctx, reg.references[i].data, (ids[i] as JsonObject)?["data"], $"{path}.references[{i}]");
                return c1;
            }
            // version 2: match by rid, so references can be added and removed
            var byRid = new Dictionary<long, AssetTypeReferencedObject>();
            foreach (var r in reg.references) byRid[r.rid] = r;
            var list = new List<AssetTypeReferencedObject>(ids.Count);
            int c = 0;
            foreach (var jn in ids)
            {
                var jo = jn as JsonObject;
                long rid = J.Long(jo?["rid"]) ?? throw new InvalidOperationException($"{path}: reference without rid");
                if (byRid.TryGetValue(rid, out var r))
                {
                    if (r.data != null && !r.data.IsDummy)
                        c += ApplyValues(ctx, r.data, jo["data"], $"{path}.references[rid {rid}]");
                    list.Add(r);
                }
                else
                {
                    var ty = jo["type"] as JsonObject;
                    var tref = new AssetTypeReference(J.Str(ty?["class"]) ?? "", J.Str(ty?["ns"]) ?? "", J.Str(ty?["asm"]) ?? "");
                    var tmpl = Template(ctx, tref);
                    var data = ValueBuilder.DefaultValueFieldFromTemplate(tmpl);
                    ApplyValues(ctx, data, jo["data"], $"{path}.references[rid {rid}]");
                    list.Add(new AssetTypeReferencedObject { rid = rid, type = tref, data = data });
                    c++;
                }
            }
            c += reg.references.Count(r => !list.Contains(r));   // removed ones
            reg.references = list;
            return c;
        }

        if (t.IsArray)
        {
            if (vt == AssetValueType.ByteArray) return 0;
            var arr = n as JsonArray;
            if (arr == null) return 0;
            int c = 0;
            if (arr.Count != f.Children.Count)
            {
                // only veterancy effects may change the structure
                if (!path.Contains(".LevelBuffs") && !path.Contains(".RequiredExperiencePerLevel")
                    && !(path.Contains(".references[") && path.EndsWith("._list"))) throw new InvalidOperationException($"{path}: array length changed ({f.Children.Count} -> {arr.Count})");
                while (f.Children.Count < arr.Count) f.Children.Add(ValueBuilder.DefaultValueFieldFromArrayTemplate(f));
                if (f.Children.Count > arr.Count) f.Children.RemoveRange(arr.Count, f.Children.Count - arr.Count);
                if (f.Value != null) f.Value.AsArray = new AssetTypeArrayInfo(arr.Count);
                c++;
            }
            for (int i = 0; i < arr.Count; i++) c += ApplyValues(ctx, f.Children[i], arr[i], $"{path}[{i}]");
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
                        int iv = (int)ToRange(ctx, v, vt == AssetValueType.Int8 ? sbyte.MinValue : vt == AssetValueType.Int16 ? short.MinValue : int.MinValue,
                                                         vt == AssetValueType.Int8 ? sbyte.MaxValue : vt == AssetValueType.Int16 ? short.MaxValue : int.MaxValue, path);
                        if (f.AsInt != iv) { f.AsInt = iv; return 1; }
                        return 0;
                    }
                case AssetValueType.UInt8:
                case AssetValueType.UInt16:
                case AssetValueType.UInt32:
                    {
                        uint uv = (uint)ToRange(ctx, v, 0, vt == AssetValueType.UInt8 ? byte.MaxValue : vt == AssetValueType.UInt16 ? ushort.MaxValue : uint.MaxValue, path);
                        if (f.AsUInt != uv) { f.AsUInt = uv; return 1; }
                        return 0;
                    }
                case AssetValueType.Int64:
                    {
                        long lv = J.Long(n) ?? (long)ToRange(ctx, v, -9e18, 9e18, path);
                        if (f.AsLong != lv) { f.AsLong = lv; return 1; }
                        return 0;
                    }
                case AssetValueType.Float:
                    {
                        // finite doubles beyond the float range would become Infinity
                        float fv = double.IsFinite(v) ? (float)Math.Clamp(v, float.MinValue, float.MaxValue) : (float)v;
                        if (f.AsFloat != fv && !(float.IsNaN(f.AsFloat) && float.IsNaN(fv))) { f.AsFloat = fv; return 1; }
                        return 0;
                    }
                case AssetValueType.Double:
                    if (f.AsDouble != v && !(double.IsNaN(f.AsDouble) && double.IsNaN(v))) { f.AsDouble = v; return 1; }
                    return 0;
                default:
                    return 0;
            }
        }

        if (f.Children.Count == 1 && f.Children[0].TemplateField.IsArray && f.Children[0].FieldName == "Array")
            return ApplyValues(ctx, f.Children[0], n, path);

        var obj = n as JsonObject;
        if (obj == null) return 0;
        int sum = 0;
        foreach (var c in f.Children)
            if (obj.TryGetPropertyValue(c.FieldName, out var child))
                sum += ApplyValues(ctx, c, child, path + "." + c.FieldName);
        return sum;
    }

    /// <summary>Template for a managed-reference class; imports the type from a donor bundle if needed.</summary>
    static AssetTypeTemplateField Template(Ctx ctx, AssetTypeReference tref)
    {
        if (ctx.Imported.TryGetValue(tref, out var have)) return have;
        var t = ctx.RefMan.GetTemplateField(tref);
        if (t != null) return t;

        var meta = ctx.Inst.file.Metadata;
        var donorPath = ctx.DonorFor?.Invoke(tref.ClassName)
            ?? throw new InvalidOperationException($"type {tref.ClassName} is unknown in this bundle and no donor bundle is known");
        var dbun = ctx.Am.LoadBundleFile(donorPath, true);
        TypeTreeType src = null; AssetsFileMetadata dmeta = null;
        int n = dbun.file.BlockAndDirInfo.DirectoryInfos.Count();
        for (int d = 0; d < n && src == null; d++)
        {
            if (!dbun.file.IsAssetsFile(d)) continue;
            var dinst = ctx.Am.LoadAssetsFileFromBundle(dbun, d, false);
            dmeta = dinst.file.Metadata;
            src = dmeta.RefTypes?.FirstOrDefault(r => r.IsRefType && tref.Equals(r.TypeReference));
        }
        if (src == null) throw new InvalidOperationException($"type {tref.ClassName} not found in donor {Path.GetFileName(donorPath)}");
        if (!src.TypeBlobIsDefinition) throw new InvalidOperationException($"type {tref.ClassName}: donor has no inline type tree");

        meta.RefTypes ??= new List<TypeTreeType>();
        // For ref types the "script type index" is simply the entry's own position in the RefTypes
        // list (0, 1, 2 …, verified in DoW4 bundles) - it does not point into ScriptTypes.
        int newIndex = meta.RefTypes.Count;
        var copy = new TypeTreeType
        {
            TypeId = src.TypeId, IsStrippedType = src.IsStrippedType, ScriptTypeIndex = (ushort)newIndex,
            ScriptIdHash = src.ScriptIdHash, TypeHash = src.TypeHash, ExtTypeHash = src.ExtTypeHash,
            TypeBlobIsDefinition = src.TypeBlobIsDefinition, TypeBlob = src.TypeBlob, IsRefType = true,
            TypeDependencies = src.TypeDependencies, TypeReference = tref,
        };
        if (meta.RefTypes.Any(r => r.ScriptTypeIndex != meta.RefTypes.IndexOf(r)))
            throw new InvalidOperationException("unexpected ref type layout in this bundle - type import not supported here");
        meta.RefTypes.Add(copy);
        // the MonoBehaviour type lists the ref types it uses (indices into RefTypes)
        foreach (var mt in meta.TypeTreeTypes)
            if (mt.TypeDependencies != null && mt.TypeDependencies.Length > 0 && !mt.TypeDependencies.Contains(newIndex))
                mt.TypeDependencies = mt.TypeDependencies.Append(newIndex).ToArray();
        var tmpl = new AssetTypeTemplateField();
        tmpl.FromTypeTree(copy);
        ctx.Imported[tref] = tmpl;
        ctx.Log?.Add($"  imported type {tref.ClassName} from {Path.GetFileName(donorPath)} as ref type #{newIndex}");
        return tmpl;
    }
}
