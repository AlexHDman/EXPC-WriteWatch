using WriteWatch;
using System.Globalization;
using System.Text.Json;
using System.IO;

class Tests
{
    static int passed;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label); passed++;
    }
    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        if (args is ["--scheduler-checks"])
        {
            // Exercise real COM definitions without registering or changing any task.
            using var scheduler = new Microsoft.Win32.TaskScheduler.TaskService();
            using var def = scheduler.NewTask();
            Check(!Service.IsCollectorTask(def), "empty task rejected");
            def.RegistrationInfo.Description = Service.Description;
            def.Principal.UserId = "SYSTEM";
            def.Principal.LogonType = Microsoft.Win32.TaskScheduler.TaskLogonType.ServiceAccount;
            def.Actions.Add(new Microsoft.Win32.TaskScheduler.ExecAction(Service.Binary, "--collector", Service.Home));
            Check(Service.IsCollectorTask(def), "collector action accepted");
            def.RegistrationInfo.Description = "Other application";
            Check(!Service.IsCollectorTask(def), "foreign task rejected");
            def.RegistrationInfo.Description = Service.Description;
            var exec = (Microsoft.Win32.TaskScheduler.ExecAction)def.Actions[0];
            exec.Arguments = "--other";
            Check(!Service.IsCollectorTask(def), "foreign arguments rejected");
            exec.Arguments = "--collector";
            exec.Path = Path.Combine(Service.Home, "other.exe");
            Check(!Service.IsCollectorTask(def), "foreign executable rejected");
            exec.Path = Service.Binary;
            def.Principal.UserId = "S-1-5-19";
            Check(!Service.IsCollectorTask(def), "different service identity rejected");
            def.Principal.UserId = "SYSTEM";
            def.Actions.Add(new Microsoft.Win32.TaskScheduler.ExecAction(Service.Binary, "--collector", Service.Home));
            Check(!Service.IsCollectorTask(def), "multiple actions rejected");
            return;
        }
        var work = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "WriteWatch Тест " + Guid.NewGuid())).FullName;
        try
        {
            var h = new History();
            // Generated inputs only. No customer reports or external drives are needed.
            var host = "EXAMPLE-PC";
            var manifest = JsonSerializer.Serialize(new { computer_name = host, producer_version = "example" });
            string Smart(string date, int hours, int wear) => JsonSerializer.Serialize(new
            {
                physical_identity = "PHYS#Example SSD#SAMPLE",
                model = "Example SSD",
                captured_at = date,
                smart_health_log = new { power_on_hours = hours, percentage_used = wear, media_errors = 0 }
            });
            string Archive(string name, Dictionary<string, string> entries)
            {
                var dest = Path.Combine(work, name);
                using var z = System.IO.Compression.ZipFile.Open(dest, System.IO.Compression.ZipArchiveMode.Create);
                foreach (var pair in entries)
                {
                    using var writer = new StreamWriter(z.CreateEntry(pair.Key).Open());
                    writer.Write(pair.Value);
                }
                return dest;
            }
            var legacy = Archive("legacy.zip", new()
            {
                ["manifest.json"] = manifest,
                ["NVMe_Health.json"] = Smart("2025-01-01T12:00:00Z", 100, 2)
            });
            var content = JsonSerializer.Serialize(new
            {
                sources = new[] { new { path = "manifest.json", sha256 = "a" }, new { path = "NVMe_Health.json", sha256 = "b" } },
                contents = new { a = new { data = manifest }, b = new { data = Smart("2025-01-02T12:00:00Z", 124, 3) } }
            });
            var compact = Archive("compact.zip", new() { ["Evidence.json"] = content, ["AI.md"] = "Sample" });
            h.Load([compact, legacy]);
            h.Load([legacy, compact]);
            Check(h.Errors.Count == 0 && h.Items.Count == 2, "two archive formats and deduplication");
            Check(h.Items[0].Get("hours") == 100 && h.Items[1].Get("wear") == 3, "sample time ordering");
            var md = Report.Export(work, h.Items, [], true, host);
            var reopened = new History();
            reopened.Load([md]);
            Check(reopened.Items.Count == 2 && reopened.Items.All(s => s.Host == host), "Markdown round trip");
            reopened.Load([legacy, compact, md]);
            Check(reopened.Items.Count == 2, "combined history stays unique");
            var time = DateTimeOffset.Now;
            var root = Path.Combine(work, "stats");
            var sample = new Slice { End = time, Seconds = 60, Logical = 123, Files = { { Path.Combine(work, "secret-folder", "file.dat"), 123 } }, Drives = [new("3 C:", "id", 456, 32, 101)] };
            Store.Put(root, sample); Store.Put(root, sample);
            var loaded = Store.Read(root, time.AddHours(-1), out int errors);
            var sum = new Summary(loaded);
            Check(new Summary(Store.Read(root, time.AddHours(-1), out _, true)).Top(1).Single().Value == 123, "window ranking");
            Check(errors == 0 && sum.Data.Count == 1 && sum.Write == 456 && sum.Logical == 123, "atomic minute and separate logical / physical totals");
            var report = Report.Export(work, [], loaded, true);
            Check(!File.ReadAllText(report).Contains("secret-folder"), "path privacy");
            Store.Rotate(root, time.AddDays(8));
            Check(!Directory.EnumerateFiles(root, "*.ww").Any() && File.Exists(report), "7 days, reports retained");
            Store.Put(root, sample); Store.Rotate(root, time, 1);
            Check(!Directory.EnumerateFiles(root, "*.ww").Any(), "byte cap");
            Shot S(string host, string serial, int hours, double speed = 0) => Shot.Make(host, "", "Same", serial, 100, time.AddHours(hours),
                speed > 0 ? "TEST" : "SMART", speed > 0 ? new() { { "write", speed } } : new() { { "media", 0 }, { "hours", 80000 } }, hours.ToString());
            var isolation = new History { Items = [S("A", "1", 0), S("B", "1", 0), S("A", "2", 0), S("A", "", 1), S("A", "", 2)] };
            isolation.Normalize(); Check(isolation.Items.GroupBy(s => s.Key).Count() == 5, "host, replacement, weak ID isolation");
            var perf = new Analysis([S("A", "1", 0, 1000), S("A", "1", 24, 500), S("A", "1", 48, 480)]);
            Check(perf.Level == 3 && new Analysis(perf.All.Take(2)).Level != 4, "sustained vs single drop");
            var problem = S("A", "1", 1); problem.M["media"] = 5;
            Check(new Analysis([S("A", "1", 0), problem]).Level == 3, "media error increase");
            problem.M["critical"] = 1;
            Check(new Analysis([problem]).Level == 4, "critical warning");
            Console.WriteLine($"PASS {passed} checks");
        }
        finally
        {
            if (Path.GetDirectoryName(work) == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) && Path.GetFileName(work).StartsWith("WriteWatch Тест ")) Directory.Delete(work, true);
        }
    }
}
