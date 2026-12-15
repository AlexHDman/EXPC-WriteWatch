global using System.IO;
global using System.Globalization;
global using System.Text;
global using System.Text.Json;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WriteWatch;

public record Shot(string Host, string Id, string Model, string Serial, long Size, DateTimeOffset At,
    string Kind, Dictionary<string, double> M, string Profile = "", string Role = "", string Version = "", string Session = "")
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => $"{Host.ToUpperInvariant()}|{Id.ToUpperInvariant()}";
    public double? Get(string key) => M.TryGetValue(key, out var value) ? value : null;

    public static Shot Make(string host, string id, string model, string serial, long size,
        DateTimeOffset at, string kind, Dictionary<string, double> m, string scope)
    {
        var parts = id.Split('#');
        if (id.StartsWith("PHYS#", StringComparison.OrdinalIgnoreCase) && parts.Length >= 3)
        {
            if (model.Length == 0) model = parts[1];
            if (serial.Length == 0) serial = parts[2];
            id = "";
        }
        if (Regex.IsMatch(serial, @"^(IDX\d+|0+|unknown|n/a|none|-)$", RegexOptions.IgnoreCase)) serial = "";
        if (Regex.IsMatch(id, @"^(?:[a-z]:\\?|(?:PD|IDX|PhysicalDrive)?\d+|unknown|n/a|-)$", RegexOptions.IgnoreCase)) id = "";
        if (serial.Length > 0) id = "PHYS#" + model.Trim() + "#" + serial.Trim();
        if (id.Length == 0) id = $"LOCAL#{model}#{size}#{scope}";
        return new(host.Trim(), id, model.Length == 0 ? "Диск" : model, serial, size, at, kind, m);
    }
}

public class History
{
    public List<Shot> Items = [];
    public List<string> Errors = [];
    public void Normalize()
    {
        // Split conflicting capacities, even if a controller reuses a serial.
        var list = new List<Shot>();
        foreach (var group in Items.GroupBy(s => s.Key))
        {
            var sizes = group.Select(s => s.Size).Where(n => n > 0).Distinct().ToList();
            var rows = sizes.Count < 2 ? group.AsEnumerable() : group.Select(s => s with { Id = s.Id + "@" + s.Size });
            list.AddRange(rows.GroupBy(s => (s.Key, s.At.ToUnixTimeSeconds(), s.Kind, s.Profile))
                .Select(g => g.OrderByDescending(x => x.Role != "").ThenByDescending(x => x.M.Count).First()));
        }
        Items = list.OrderBy(s => s.At).ToList();
    }

    public void Load(IEnumerable<string> paths)
    {
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (Directory.Exists(path))
                {
                    var opt = new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        MaxRecursionDepth = 5,
                        AttributesToSkip = FileAttributes.ReparsePoint,
                        IgnoreInaccessible = true
                    };
                    Load(Directory.EnumerateFiles(path, "*", opt).Where(p => Regex.IsMatch(p, @"(?i)\.(zip|md|json)$|ssd_benchmark_history\.log$")));
                }
                else Read(path);
            }
            catch (Exception e) { Errors.Add(Path.GetFileName(path) + " · " + e.Message); }
        }
        Normalize();
    }

    static bool Relevant(string name) => Regex.IsMatch(name, @"(?i)^(manifest|evidence|.*(smart|storage_?history|nvme|ssd_benchmark|storage_correlation).*)\.json$|^ssd_benchmark_history\.log$|^AI\.md$");
    static string Val(JsonElement el, params string[] names)
    {
        if (el.ValueKind == JsonValueKind.Object)
            foreach (var n in names) if (el.TryGetProperty(n, out var p) && p.ValueKind is JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False) return p.ToString().Trim();
        return "";
    }
    static JsonElement Sub(JsonElement el, string k) => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(k, out var p) ? p : default;
    static double? Number(JsonElement e, params string[] keys) => double.TryParse(Val(e, keys), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;
    static DateTimeOffset? Time(string s) => DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t) ? t : null;
    public static string Fingerprint(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];
    const int Limit = 16 * 1024 * 1024;
    void Read(string path)
    {
        var files = new List<(string Name, string Body)>();
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".zip")
        {
            using var z = ZipFile.OpenRead(path);
            long left = 32L * 1024 * 1024;
            foreach (var e in z.Entries.Where(x => Relevant(x.Name)))
            {
                if (e.Length > Limit || (left -= e.Length) < 0 || files.Count >= 512) throw new InvalidDataException("Превышен лимит архива");
                using var stream = e.Open();
                var bytes = new byte[e.Length];
                stream.ReadExactly(bytes);
                files.Add((e.Name, Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')));
            }
        }
        else
        {
            if (new FileInfo(path).Length > Limit) throw new InvalidDataException("Больше 16 МиБ");
            var body = File.ReadAllText(path);
            if (ext == ".md")
            {
                const string tag = "\u0060\u0060\u0060writewatch-v1";
                int pos = body.IndexOf(tag, StringComparison.Ordinal);
                if (pos < 0) return;
                var json = body[(pos + tag.Length)..].Split("\u0060\u0060\u0060")[0];
                var shots = JsonSerializer.Deserialize<List<Shot>>(json) ?? [];
                foreach (var s in shots)
                    if (s is { Host.Length: > 0, Id.Length: > 0, Model: not null, M: not null, Serial: not null, Role: not null, Profile: not null } && s.At != default && s.Kind is "SMART" or "TEST" or "SESSION" or "DISK")
                        Items.Add(s);
                return;
            }
            files.Add((Path.GetFileName(path), body));
        }
        foreach (var f in files.Where(f => f.Name.Equals("Evidence.json", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            using var doc = JsonDocument.Parse(f.Body);
            var contents = Sub(doc.RootElement, "contents");
            var sources = Sub(doc.RootElement, "sources");
            if (sources.ValueKind != JsonValueKind.Array) continue;
            foreach (var source in sources.EnumerateArray())
            {
                var name = Path.GetFileName(Val(source, "path"));
                if (!Relevant(name) || files.Count >= 512) continue;
                var data = Val(Sub(contents, Val(source, "sha256")), "data");
                if (data.Length > 0)
                {
                    if (files.Sum(x => (long)x.Body.Length) + data.Length > 32L * 1024 * 1024) throw new InvalidDataException("Превышен лимит Evidence");
                    files.Add((name, data));
                }
            }
        }
        string host = "", version = "", session = "";
        DateTimeOffset? fallback = null;
        var manifest = files.FirstOrDefault(x => x.Name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)).Body;
        if (manifest != null)
        {
            using var doc = JsonDocument.Parse(manifest);
            var root = doc.RootElement;
            host = Val(root, "computer_name");
            version = Val(root, "producer_version");
            session = Val(Sub(root, "session"), "session_id");
            fallback = Time(Val(root, "created_at"));
        }
        var scope = Fingerprint(session.Length > 0 ? session : string.Join("", files.Select(f => f.Body)));
        foreach (var (name, body) in files)
        {
            if (name.Equals("Evidence.json", StringComparison.OrdinalIgnoreCase) || name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                string computer = host.Length > 0 ? host : "Без ПК · " + scope[..8];
                if (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var line in body.Split('\n'))
                    {
                        var p = line.Trim().Split('|');
                        if (p.Length != 8 || !p[1].StartsWith("PHYS#") || !long.TryParse(p[0], out var unix)) continue;
                        double Rate(string v) => Math.Round(double.Parse(v, CultureInfo.InvariantCulture) * 1.048576, 3);
                        double r = Rate(p[6]), w = Rate(p[7]);
                        if (!double.IsFinite(r + w) || r < 0 || w < 0) continue;
                        Items.Add(Shot.Make(computer, p[1], "", "", 0, DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime(),
                            "TEST", new() { { "read", r }, { "write", w } }, scope) with
                        { Profile = string.Join("/", p[2..6]) });
                    }
                    continue;
                }
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (Val(root, "computer_name", "hostname", "host") is { Length: > 0 } pc) computer = pc;
                if (root.ValueKind == JsonValueKind.Array)
                    foreach (var item in root.EnumerateArray()) Parse(item, default);
                else if (Sub(root, "sessions") is { ValueKind: JsonValueKind.Array } sessions)
                {
                    foreach (var item in sessions.EnumerateArray())
                        if (Val(item, "status").Equals("COMPLETED", StringComparison.OrdinalIgnoreCase)) Parse(item, root, true);
                }
                else if (Sub(root, "disks") is { ValueKind: JsonValueKind.Array } disks)
                    foreach (var disk in disks.EnumerateArray()) Parse(disk, root);
                else Parse(root, default);

                void Parse(JsonElement el, JsonElement parent, bool history = false)
                {
                    var at = Time(Val(el, "captured_at", "start_time", "timestamp", "assessed_at", "end_time")) ?? Time(Val(parent, "captured_at", "timestamp")) ?? fallback;
                    if (!at.HasValue && Number(Sub(el, "local_time"), "time_t") is double ts) at = DateTimeOffset.FromUnixTimeSeconds((long)ts).ToLocalTime();
                    if (!at.HasValue) return;
                    var data = new Dictionary<string, double>();
                    var id = Val(el, "physical_identity", "disk", "unique_id");
                    var model = Val(el, "model", "model_name");
                    if (id == "" && model == "") return;
                    var smart = Sub(el, "smart_health_log");
                    if (smart.ValueKind != JsonValueKind.Object) smart = Sub(el, "nvme_smart_health_information_log");
                    var ata = Sub(el, "ata_smart");
                    var test = Number(el, "write_mb_s", "read_mb_s") != null;
                    var kind = history ? "SESSION" : test ? "TEST" : "SMART";
                    var shot = Shot.Make(computer, id, model, Val(el, "serial_number", "serial"), (long)(Number(el, "capacity_bytes", "size_bytes") ?? Number(Sub(el, "user_capacity"), "bytes") ?? 0),
                        at.Value, kind, data, scope + "#" + Val(el, "physical_disk_index")) with
                    { Version = version, Session = session };
                    if (test)
                    {
                        shot = shot with { Role = Val(el, "run_role"), Profile = string.Join("/", new[] { "block_size", "queue_depth", "test_file_size", "pass_count" }.Select(k => Val(el, k))) };
                        if (Val(el, "stable") != "") data["stable"] = Val(el, "stable") == "True" ? 1 : 0;
                    }
                    foreach (var (key, aliases) in Fields)
                    {
                        var value = Number(smart, aliases) ?? Number(ata, aliases) ?? Number(el, aliases);
                        if (value.HasValue) data[key] = value.Value;
                    }
                    if (Number(Sub(el, "power_on_time"), "hours") is double hours) data["hours"] = hours;
                    if (Number(Sub(el, "temperature"), "current", "celsius") is double temp) data["temp"] = temp;
                    var attrs = Sub(ata, "attributes");
                    if (attrs.ValueKind != JsonValueKind.Array) attrs = Sub(Sub(el, "ata_smart_attributes"), "table");
                    if (attrs.ValueKind != JsonValueKind.Array) attrs = Sub(el, "attributes");
                    if (attrs.ValueKind == JsonValueKind.Array)
                        foreach (var a in attrs.EnumerateArray())
                        {
                            if (Number(a, "id") is not double num || (Number(a, "raw") ?? Number(Sub(a, "raw"), "value")) is not double raw) continue;
                            Attribute(data, (int)num, (long)raw);
                        }
                    if (data.Count > 0 && !Val(el, "format").Contains("storage_correlation")) Items.Add(shot);
                }
            }
            catch (Exception e) { Errors.Add(name + " · " + e.Message); }
        }
    }

    public static void Attribute(Dictionary<string, double> m, int id, long raw)
    {
        var key = id.ToString("X2");
        if ("04 05 09 BB BC C0 C1 C5 C6 C7 E7 E8 E9 CA AD B1".Split(' ').Contains(key)) m[key] = raw;
        if (id == 9) m.TryAdd("hours", raw & 0xffffffff);
        if (id == 194 && (raw & 255) is > 0 and < 130) m.TryAdd("temp", raw & 255);
    }
    static readonly Dictionary<string, string[]> Fields = new()
    {
        ["hours"] = ["power_on_hours"],
        ["cycles"] = ["power_cycles", "power_cycle_count"],
        ["wear"] = ["percentage_used", "percent_used"],
        ["spare"] = ["available_spare_percent", "available_spare"],
        ["threshold"] = ["available_spare_threshold_percent", "available_spare_threshold"],
        ["duw"] = ["data_units_written"],
        ["dur"] = ["data_units_read"],
        ["unsafe"] = ["unsafe_shutdowns"],
        ["media"] = ["media_and_data_integrity_errors", "media_errors"],
        ["log"] = ["error_information_log_entries", "error_log_entries", "num_err_log_entries"],
        ["critical"] = ["critical_warning"],
        ["temp"] = ["composite_temperature_celsius", "temperature_c", "temperature"],
        ["read"] = ["read_mb_s"],
        ["write"] = ["write_mb_s"],
        ["05"] = ["reallocated_sectors"],
        ["C5"] = ["pending_sectors"],
        ["C6"] = ["offline_uncorrectable"],
        ["C7"] = ["udma_crc_errors"],
        ["BB"] = ["reported_uncorrectable"]
    };
}
