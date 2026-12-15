using System.Security.Principal;
using System.Security.AccessControl;
using System.Diagnostics;
using Microsoft.Win32.TaskScheduler;
using Task = System.Threading.Tasks.Task;

namespace WriteWatch;

public record Pulse(DateTimeOffset Started, DateTimeOffset Seen, bool Running, string Error, int Pid)
{
    public bool Live => Running && Seen > DateTimeOffset.Now.AddSeconds(-40);
}

public static class Service
{
    public const string Name = "EXPC-WriteWatch";
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name);
    public static readonly string Binary = Path.Combine(Home, Name + ".exe");
    public static readonly string Data = Path.Combine(Home, "Minutes");
    public static readonly string Reports = Path.Combine(Home, "Reports");
    static readonly string StopFile = Path.Combine(Home, "stop.signal");
    static readonly string StatusFile = Path.Combine(Home, "status.json");
    internal const string Description = "EXPC WriteWatch • локальная диагностика дисков, ETW и PhysicalDisk";
    public static Pulse? Status()
    {
        if (!File.Exists(StatusFile)) return null;
        using var f = new FileStream(StatusFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return JsonSerializer.Deserialize<Pulse>(f);
    }
    static void Set(DateTimeOffset start, bool running, string message = "")
        => Store.Save(StatusFile, JsonSerializer.Serialize(new Pulse(start, DateTimeOffset.Now, running, message, Environment.ProcessId)));
    public static bool Admin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    public static int Request(string action)
    {
        if (Admin) { Control(action); return 0; }
        using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, action) { UseShellExecute = true, Verb = "runas" });
        if (p == null || !p.WaitForExit(55000)) throw new TimeoutException("Нет ответа диспетчера задач");
        return p.ExitCode;
    }

    static void SecureFolder()
    {
        var folder = new DirectoryInfo(Home);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        if (!folder.Exists)
        {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.SetOwner(admins);
            void Grant(IdentityReference id, FileSystemRights rights) => acl.AddAccessRule(new FileSystemAccessRule(id, rights,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Grant(admins, FileSystemRights.FullControl); Grant(system, FileSystemRights.FullControl);
            Grant(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadAndExecute);
            folder.Create(acl);
        }
        folder.Refresh();
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Недопустимое перенаправление папки");
        var access = folder.GetAccessControl();
        var owner = access.GetOwner(typeof(SecurityIdentifier));
        if (!admins.Equals(owner) && !system.Equals(owner)) throw new IOException("Неизвестный владелец папки");
        foreach (FileSystemAccessRule rule in access.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow && !admins.Equals(rule.IdentityReference) && !system.Equals(rule.IdentityReference)
                && (rule.FileSystemRights & ~(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize)) != 0)
                throw new IOException("Папка сборщика доступна для записи посторонним");
    }

    // Validate the whole action and service identity before changing an existing task.
    internal static bool IsCollectorTask(TaskDefinition def)
    {
        if (def.RegistrationInfo.Description != Description ||
            def.Principal.LogonType != TaskLogonType.ServiceAccount ||
            def.Actions.Count != 1 || def.Actions[0] is not ExecAction exec ||
            !Binary.Equals(exec.Path, StringComparison.OrdinalIgnoreCase) ||
            !Home.Equals(exec.WorkingDirectory, StringComparison.OrdinalIgnoreCase) ||
            exec.Arguments != "--collector") return false;
        var user = def.Principal.UserId;
        if (string.IsNullOrWhiteSpace(user)) return false;
        if (user.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) || user == "S-1-5-18") return true;
        if (!user.Contains('\\') && !user.Equals("СИСТЕМА", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return ((SecurityIdentifier)new NTAccount(user).Translate(typeof(SecurityIdentifier)))
                .IsWellKnown(WellKnownSidType.LocalSystemSid);
        }
        catch (IdentityNotMappedException) { return false; }
    }

    public static void Control(string action)
    {
        if (!Admin) throw new UnauthorizedAccessException("Нужны права администратора");
        using var mutex = new Mutex(true, @"Global\EXPC-WriteWatch-v01-Control", out bool single);
        if (!single) throw new InvalidOperationException("Управление уже выполняется");
        using var scheduler = new TaskService();
        using var old = scheduler.GetTask(@"\" + Name);
        if (old != null && !IsCollectorTask(old.Definition))
            throw new IOException("Имя задачи занято. Чужая задача сохранена.");
        if (action is "--stop" or "--remove")
        {
            if (old == null) return;
            SecureFolder();
            old.Enabled = false;
            Store.Save(StopFile, "stop");
            for (int i = 0; i < 60 && old.State == TaskState.Running; i++) Thread.Sleep(300);
            if (old.State == TaskState.Running) throw new IOException("Сборщик ещё не завершился");
            if (action == "--remove") scheduler.RootFolder.DeleteTask(Name, true);
            Set(DateTimeOffset.Now, false, action == "--remove" ? "Задача удалена" : "");
            return;
        }
        if (action != "--start") throw new ArgumentException();
        if (old?.State == TaskState.Running) return;
        SecureFolder();
        if (!Binary.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(Binary) && old == null && !File.Exists(StatusFile)) throw new IOException("В папке уже есть неизвестный EXE");
            var tmp = Path.Combine(Home, Guid.NewGuid().ToString("N") + ".tmp");
            File.Copy(Environment.ProcessPath!, tmp);
            File.Move(tmp, Binary, true);
        }
        File.Delete(StopFile);
        using var def = scheduler.NewTask();
        def.RegistrationInfo.Description = Description;
        def.Principal.RunLevel = TaskRunLevel.Highest;
        def.Triggers.Add(new BootTrigger { Delay = TimeSpan.FromSeconds(15) });
        def.Actions.Add(new ExecAction(Binary, "--collector", Home));
        var s = def.Settings;
        s.DisallowStartIfOnBatteries = false; s.StopIfGoingOnBatteries = false;
        s.StartWhenAvailable = true; s.ExecutionTimeLimit = TimeSpan.Zero;
        s.MultipleInstances = TaskInstancesPolicy.IgnoreNew;
        s.RestartCount = 10; s.RestartInterval = TimeSpan.FromMinutes(1);
        Set(DateTimeOffset.Now, false, "Запуск…");
        using var task = scheduler.RootFolder.RegisterTaskDefinition(Name, def, old == null ? TaskCreation.Create : TaskCreation.Update, "SYSTEM", null, TaskLogonType.ServiceAccount);
        task.Run();
        for (int i = 0; i < 60; i++)
        {
            Thread.Sleep(400);
            if (Status() is Pulse pulse && pulse.Error != "Запуск…")
            {
                if (pulse.Live) return;
                throw new IOException(pulse.Error);
            }
        }
        throw new TimeoutException("Нет ответа сборщика");
    }

    public static int Collect()
    {
        if (!WindowsIdentity.GetCurrent().IsSystem || !Binary.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return 5;
        using var mutex = new Mutex(true, @"Global\EXPC-WriteWatch-v01-Collector", out bool single);
        if (!single) return 0;
        var start = DateTimeOffset.Now;
        try
        {
            SecureFolder();
            if (File.Exists(StopFile)) return 0;
            using var kernel = new KernelStream();
            var prev = Hardware.Counters();
            var disks = Hardware.Read();
            kernel.Start();
            Set(start, true);
            var elapsed = Stopwatch.StartNew();
            var previous = TimeSpan.Zero;
            var totals = new Dictionary<string, Traffic>();
            double peak = 0; var lastDay = DateTime.MinValue;
            string warning = "";
            while (true)
            {
                for (int i = 0; i < 10 && !File.Exists(StopFile); i++) Thread.Sleep(500);
                bool stop = File.Exists(StopFile);
                if (!kernel.Alive) throw new IOException("Чтение ETW прервано");
                var now = Hardware.Counters();
                var interval = elapsed.Elapsed - previous;
                previous += interval;
                double rate = 0; foreach (var c in now)
                {
                    if (prev.FirstOrDefault(p => p.Name == c.Name) is not Counter p || c.Write < p.Write || c.Read < p.Read) continue;
                    rate += (c.Write - p.Write) / Math.Max(.01, interval.TotalSeconds); int index = int.Parse(c.Name.Split(' ')[0]);
                    var id = disks.FirstOrDefault(d => d.Index == index)?.Info.Id ?? "PD" + index + "@" + start.UtcTicks;
                    var v = totals.GetValueOrDefault(c.Name) ?? new(c.Name, id, 0, 0, 0);
                    totals[c.Name] = v with { Write = v.Write + c.Write - p.Write, Read = v.Read + c.Read - p.Read, Peak = Math.Max(v.Peak, (c.Write - p.Write) / Math.Max(.01, interval.TotalSeconds)) };
                }
                peak = Math.Max(peak, rate); prev = now;
                if (previous.TotalSeconds >= 60 || stop)
                {
                    var sample = kernel.Drain();
                    sample.Peak = peak; peak = 0; sample.End = DateTimeOffset.Now; sample.Seconds = previous.TotalSeconds;
                    sample.Drives = totals.Values.ToList();
                    Store.Put(Data, sample);
                    totals.Clear(); elapsed.Restart(); previous = TimeSpan.Zero;
                    if (!stop && lastDay != DateTime.Today)
                    {
                        try
                        {
                            disks = Hardware.Read();
                            var history = new History();
                            if (Directory.Exists(Reports)) history.Load([Reports]);
                            history.Items.AddRange(disks.Select(d => d.Info)); history.Normalize();
                            Report.Export(Reports, history.Items, Store.Read(Data, DateTimeOffset.Now.AddDays(-1), out _, true), true);
                            lastDay = DateTime.Today; warning = "";
                        }
                        catch (Exception e) { warning = "Отчёт · " + e.Message; }
                    }
                    if (sample.Lost > 0) warning = "Потери ETW · " + sample.Lost;
                }
                if (stop) break;
                if (elapsed.Elapsed.Seconds % 15 < 5) Set(start, true, warning);
            }
            Set(start, false);
            return 0;
        }
        catch (Exception e) { Set(start, false, e.Message); return 1; }
    }
}
