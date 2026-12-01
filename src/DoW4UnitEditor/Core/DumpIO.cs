using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Reads and writes the data cache. The format is the same as tools/dow4_dump.py writes
/// (gzip, one JSON object per line, first line = header), so the Python tools can use it too.
/// </summary>
public static class DumpIO
{
    static readonly Regex NanToken = new(@"(?<=[:\[,]\s*)(-?Infinity|NaN)(?=\s*[,\]}])", RegexOptions.Compiled);

    public static (string version, List<RawObject> objs) Read(string path)
    {
        var objs = new List<RawObject>();
        string version = null;
        using var fs = File.OpenRead(path);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var sr = new StreamReader(gz, Encoding.UTF8);
        string line;
        while ((line = sr.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            // Python writes NaN / Infinity literals, which System.Text.Json does not accept
            if (line.Contains("NaN") || line.Contains("Infinity")) line = NanToken.Replace(line, "null");
            var node = JsonNode.Parse(line) as JsonObject;
            if (node == null) continue;
            if (node.ContainsKey("_header"))
            {
                version = J.Str(node["game_version"]);
                continue;
            }
            objs.Add(new RawObject
            {
                Bundle = J.Str(node["bundle"])?.Replace('/', '\\'),
                PathId = J.Long(node["path_id"]) ?? 0,
                Name = J.Str(node["name"]),
                Data = node["data"] as JsonObject ?? new JsonObject(),
            });
        }
        return (version, objs);
    }

    public static void Write(string path, string version, IEnumerable<RawObject> objs, IEnumerable<string> skipped)
    {
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
        using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
        using (var sw = new StreamWriter(gz, new UTF8Encoding(false)))
        {
            var header = new JsonObject
            {
                ["_header"] = true,
                ["game_version"] = version,
                ["skipped"] = new JsonArray(skipped.Select(s => (JsonNode)JsonValue.Create(s)).ToArray()),
                ["writer"] = "DoW4UnitEditor",
            };
            sw.WriteLine(header.ToJsonString());
            foreach (var o in objs)
            {
                var line = new JsonObject
                {
                    ["bundle"] = o.Bundle,
                    ["path_id"] = o.PathId,
                    ["name"] = o.Name,
                    ["data"] = o.Data.DeepClone(),
                };
                sw.WriteLine(line.ToJsonString());
            }
        }
        File.Move(tmp, path, true);
    }

    public static string ReadGameVersion(string gameFolder)
    {
        var p = Path.Combine(gameFolder, "version.txt");
        return File.Exists(p) ? File.ReadAllText(p).Trim() : null;
    }
}
