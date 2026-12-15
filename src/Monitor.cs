using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;
using System.Diagnostics;
using System.IO.Compression;
using K = Microsoft.Diagnostics.Tracing.Parsers.KernelTraceEventParser.Keywords;

namespace WriteWatch;

public record Traffic(string Name, string Id, long Write, long Read, double Peak);
public class Slice
{
    public DateTimeOffset End { get; set; }
    public double Peak { get; set; }
    public double Seconds { get; set; }
    public List<Traffic> Drives { get; set; } = [];
    public long Logical { get; set; }
    public int Format { get; set; }
    public long Paging { get; set; }
    public long Rejected { get; set; }
    public long Unpaired { get; set; }
    public long Lost { get; set; }
    public long FileEvents { get; set; }
    public long DiskEvents { get; set; }
    public bool Limited { get; set; }
    public Dictionary<string, long> Processes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> Dirs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> DiskEtw { get; set; } = [];
    public void Add(Dictionary<string, long> items, string key, long bytes)
    {
        if (items.TryGetValue(key, out var prev) || items.Count < 18000) items[key] = prev + bytes;
        else Limited = true;
    }
    public void Compact()
    {
        Dictionary<string, long> Top(Dictionary<string, long> items)
        {
            if (items.Count > 100) Limited = true;
            return items.OrderByDescending(p => p.Value).Take(100).ToDictionary();
        }
        Processes = Top(Processes); Files = Top(Files); Dirs = Top(Dirs);
    }
}
public sealed class KernelStream : IDisposable
{
    const string Name = "EXPC-WriteWatch-Kernel-v01";
    readonly TraceEventSession session = new(Name, TraceEventSessionOptions.Create);
    readonly object gate = new();
    Slice current = new() { Format = 1 };
    Task? reader;
    long lost;
    readonly Dictionary<int, string> names = [];
    readonly Dictionary<ulong, (string File, string Name, uint Size)> pending = [];
    public bool Alive => reader is { IsCompleted: false };
    public void Start()
    {
        session.StopOnDispose = true;
        session.BufferSizeMB = 16;
        session.EnableKernelProvider(K.DiskIO | K.DiskFileIO | K.FileIO | K.FileIOInit | K.Process | K.Thread);
        var src = session.Source;
        src.Kernel.ProcessStart += e => names.Remove(e.ProcessID);
        src.Kernel.ProcessStop += e => names.Remove(e.ProcessID);
        src.Kernel.DiskIOWrite += e =>
        {
            lock (gate)
            {
                current.DiskEvents++;
                current.Add(current.DiskEtw, "PD" + e.DiskNumber, (uint)e.TransferSize);
            }
        };
        src.Kernel.FileIOWrite += e =>
        {
            if (e.IoSize == 0) return;
            // Exclude IRP_PAGING_IO (including cache flushes). Count successful requests
            // only on OperationEnd: filters can reject Fast I/O before a successful retry.
            if ((e.IoFlags & 2) != 0)
            {
                pending.Remove(e.IrpPtr);
                lock (gate) current.Paging += (uint)e.IoSize;
                return;
            }
            if (e.IrpPtr == 0) { lock (gate) current.Unpaired++; return; }
            if (pending.Count >= 32768)
            {
                lock (gate) current.Unpaired += pending.Count;
                pending.Clear();
            }
            string file = e.FileName;
            int pid = e.ProcessID;
            string name = pid == 4 ? "System" : pid <= 0 ? "Без PID" : ProcessName(pid);
            if (string.IsNullOrWhiteSpace(file)) file = "Без пути";
            if (file.Length > 512) file = file[..255] + "…" + file[^255..];
            if (pending.ContainsKey(e.IrpPtr)) { lock (gate) current.Unpaired++; }
            pending[e.IrpPtr] = (file, name, (uint)e.IoSize);
        };
        src.Kernel.FileIOOperationEnd += e =>
        {
            if (!pending.Remove(e.IrpPtr, out var req)) return;
            var (file, name, bytes) = req;
            int slash = file.LastIndexOf('\\');
            lock (gate)
            {
                if (unchecked((int)e.NtStatus) < 0) { current.Rejected += bytes; return; }
                current.Logical += bytes;
                current.FileEvents++;
                current.Add(current.Processes, name, bytes);
                current.Add(current.Files, file, bytes);
                current.Add(current.Dirs, slash > 0 ? file[..slash] : "Без каталога", bytes);
            }
        };
        reader = Task.Factory.StartNew(() => src.Process(), TaskCreationOptions.LongRunning);
    }
    string ProcessName(int pid)
    {
        if (names.TryGetValue(pid, out string? name)) return name;
        try { using var p = Process.GetProcessById(pid); name = p.ProcessName + ".exe"; }
        catch { name = "PID " + pid; }
        if (names.Count > 8192) names.Clear();
        return names[pid] = name;
    }
    public Slice Drain()
    {
        Slice s;
        lock (gate) { s = current; current = new() { Format = 1 }; }
        var n = session.EventsLost;
        s.Lost = Math.Max(0, n - lost); lost = n;
        s.Compact();
        return s;
    }
    public void Dispose()
    {
        session.Dispose();
        try { reader?.Wait(4000); } catch (AggregateException) { }
    }
}

public static class Store
{
    public static void Save(string path, string json)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, true);
    }
    public static void Put(string folder, Slice s)
    {
        Directory.CreateDirectory(folder);
        s.Format = 1;
        string path = Path.Combine(folder, s.End.UtcTicks + ".ww");
        using (var f = new FileStream(path + ".tmp", FileMode.Create))
        using (var z = new GZipStream(f, CompressionLevel.Fastest)) JsonSerializer.Serialize(z, s);
        File.Move(path + ".tmp", path, true);
        Rotate(folder, s.End);
    }
    public static void Rotate(string folder, DateTimeOffset now, long max = 256L * 1024 * 1024)
    {
        long count = 0;
        foreach (var f in new DirectoryInfo(folder).GetFiles("*.ww").OrderByDescending(f => f.Name))
            if (long.TryParse(Path.GetFileNameWithoutExtension(f.Name), out var ticks) &&
                (ticks <= now.AddDays(-7).UtcTicks || (count += f.Length) > max))
                f.Delete();
    }
    public static List<Slice> Read(string folder, DateTimeOffset from, out int errors, bool foldRanks = false)
    {
        errors = 0;
        var result = new List<Slice>();
        if (!Directory.Exists(folder)) return result;
        // Collapse the ranking keys only for full-window summaries. Keep per-minute
        // physical counters and timings for rates, recent totals and hourly plots.
        var ranks = new Slice();
        void Merge(Dictionary<string, long> target, Dictionary<string, long> values)
        {
            foreach (var (key, n) in values)
                target[key] = target.GetValueOrDefault(key) + n;
            if (target.Count < 50000) return;
            foreach (var item in target.OrderBy(x => x.Value).Take(25000).ToArray()) target.Remove(item.Key);
            ranks.Limited = true;
        }
        foreach (var path in Directory.EnumerateFiles(folder, "*.ww").Order())
        {
            if (!long.TryParse(Path.GetFileNameWithoutExtension(path), out long ticks) || ticks <= from.UtcTicks) continue;
            try
            {
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var z = new GZipStream(f, CompressionMode.Decompress);
                var s = JsonSerializer.Deserialize<Slice>(z);
                if (s == null || s.End.UtcTicks != ticks || s.Seconds <= 0) { errors++; continue; }
                if (s.Format != 1) continue; // incompatible preflight data, never mix schemas
                if (foldRanks)
                {
                    Merge(ranks.Processes, s.Processes); Merge(ranks.Files, s.Files); Merge(ranks.Dirs, s.Dirs);
                    s.Processes = []; s.Files = []; s.Dirs = [];
                }
                result.Add(s);
            }
            catch (Exception) { errors++; }
        }
        if (foldRanks && result.Count > 0)
        {
            result[0].Processes = ranks.Processes; result[0].Dirs = ranks.Dirs; result[0].Files = ranks.Files;
            result[0].Limited |= ranks.Limited;
        }
        return result;
    }
}
