using Microsoft.Win32;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static WriteWatch.Summary;
using static WriteWatch.Plot;

namespace WriteWatch;

public partial class MainWindow : Window
{
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly string[] extra;
    readonly string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Service.Name, "folders.json");
    string reports = Path.Combine(AppContext.BaseDirectory, "Reports");
    readonly HashSet<string> folders = new(StringComparer.OrdinalIgnoreCase);
    History history = new();
    List<Device> disks = [];
    List<Analysis> groups = [];
    Summary sum = new([]);
    bool busy;
    int top;
    int hours = 24;
    DateTime next = DateTime.Now.AddMinutes(1), lastExport;
    readonly Brush muted = Brush("#BBC8D8"), warm = Brush("#F3C987");
    public Task Ready { get; private set; } = Task.CompletedTask;
    public MainWindow(string[] extra)
    {
        this.extra = extra;
        InitializeComponent();
        Machine.Text = Environment.MachineName;
        Brand.Source = BitmapFrame.Create(new Uri("pack://application:,,,/EXPC-WriteWatch;component/EXPC.ico"));
        Physical.ItemsSource = Array.Empty<object>();
        Columns(Physical, ("Физический диск", "Name", 2.5), ("Запись", "Write", 1), ("Чтение", "Read", 1), ("За 1 ч", "Hour", 1), ("За 24 ч", "Day", 1), ("Пик записи", "Peak", 1.25));
        Columns(Leaders, ("Источник", "Name", 3), ("Запись", "Write", 1.2));
        Columns(Compare, ("Показатель", "Name", 2.12), ("Первый замер", "First", 1.2), ("Предыдущий", "Prev", 1.2), ("Последний", "Last", 1.2), ("Изменение", "Delta", 1.03));
        Period.ItemsSource = new[] { "1 час", "6 часов", "12 часов", "24 часа", "3 суток", "7 суток", "Весь период" };
        Period.SelectedIndex = 3;
        Ranks.ItemsSource = new[] { "Процессы", "Файлы", "Каталоги", "DiskIO · диски" }; Ranks.SelectedIndex = 0;
        Loaded += (_, _) => Ready = Initialize();
        Closed += (_, _) => tick.Stop();
        tick.Tick += async (_, _) =>
        {
            UpdateState();
            if (busy) return;
            if (lastExport != default && lastExport.Date < DateTime.Today) await Refresh(true, true);
            else if (DateTime.Now >= next) await Refresh(false, false, true);
        };
    }
    static void Columns(DataGrid grid, params (string label, string field, double width)[] defs)
    {
        foreach (var (label, field, width) in defs)
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(ToolTipProperty, new Binding(field)));
            grid.Columns.Add(new DataGridTextColumn { Header = label, Binding = new Binding(field), Width = new DataGridLength(width, DataGridLengthUnitType.Star), ElementStyle = style });
        }
    }
    async Task Initialize()
    {
        try
        {
            Directory.CreateDirectory(reports);
            using var probe = new FileStream(Path.Combine(reports, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch { reports = Path.Combine(Path.GetDirectoryName(settings)!, "Reports"); Directory.CreateDirectory(reports); }
        try { if (File.Exists(settings)) folders.UnionWith(JsonSerializer.Deserialize<string[]>(File.ReadAllText(settings)) ?? []); } catch (Exception e) { Note(e.Message, true); }
        await Refresh(true, true);
        if (extra.Length > 0) Tab2.IsChecked = true;
        tick.Start();
    }
    void Note(string text, bool warn = false)
    {
        Foot.Text = text; Foot.ToolTip = text; Foot.Foreground = warn ? warm : muted;
    }
    void UpdateState()
    {
        try
        {
            var s = Service.Status();
            bool live = s?.Live == true;
            string error = s?.Error ?? "";
            bool stale = s is { Running: true } && !live;
            State.Text = "●  " + (stale ? "Нет отклика" : live ? "Идёт сбор" : error != "" && error != "Задача удалена" ? "Ошибка" : "Остановлен");
            State.Foreground = stale || error != "" && error != "Задача удалена" ? warm : live ? Mint : muted;
            State.ToolTip = error != "" ? error : s == null ? "Задача не запускалась" : $"Последний отклик {s.Seen.LocalDateTime:G}";
            if (stale || error != "" && error != "Задача удалена") Note(stale ? "Сборщик не отвечает. Проверьте задачу Windows." : error, true);
            var diff = live ? DateTimeOffset.Now - s!.Started : TimeSpan.FromSeconds(sum.Seconds);
            Duration.Text = $"{(int)diff.TotalHours:00}:{diff.Minutes:00}:{diff.Seconds:00}";
            Duration.ToolTip = live ? "С начала сеанса" : "Измерено за выбранный период";
            Start.IsEnabled = !live; Stop.IsEnabled = live || stale || s != null && error != "" && error != "Задача удалена";
            Remove.IsEnabled = File.Exists(Service.Binary) && error != "Задача удалена";
        }
        catch (Exception e) { Note(e.Message, true); }
    }

    async Task Refresh(bool full, bool auto = false, bool quiet = false)
    {
        if (busy) return;
        busy = true; Toolbar.IsEnabled = false; Period.IsEnabled = false;
        if (!quiet) Note("Чтение дисков и отчётов…");
        try
        {
            var warnings = new List<string>();
            if (full)
            {
                var sources = folders.Concat(extra).Concat(selected).Append(reports).Append(Service.Reports).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var h = new History();
                await Task.Run(() =>
                {
                    try { disks = Hardware.Read(); } catch (Exception e) { warnings.Add("WMI · " + e.Message); }
                    h.Load(sources.Where(p => Directory.Exists(p) || File.Exists(p)));
                    if (folders.Any(p => !Directory.Exists(p))) warnings.Add("Одна из папок WinDiag недоступна");
                    h.Items.AddRange(disks.Select(d => d.Info)); h.Normalize();
                    warnings.AddRange(h.Errors);
                });
                history = h;
                BuildHistory();
            }
            var requested = hours;
            int broken = 0;
            sum = await Task.Run(() => new Summary(Store.Read(Service.Data, DateTimeOffset.Now.AddHours(-requested), out broken, true)));
            if (broken > 0) warnings.Add($"Пропуск интервалов · {broken}");
            if (sum.Data.Sum(s => s.Lost) > 0) warnings.Add($"Потери ETW · {sum.Data.Sum(s => s.Lost)}");
            ShowMonitor();
            if (auto)
            {
                await Task.Run(() => Report.Export(reports, history.Items, sum.Data, true));
                lastExport = DateTime.Now;
            }
            if (warnings.Count > 0) Note(string.Join("  •  ", warnings), true);
            else if (!quiet) Note($"{disks.Count} дисков  ·  {history.Items.Count} записей  ·  {(auto ? "MD сохранён" : "Данные обновлены")}  ·  {DateTime.Now:HH:mm:ss}");
            UpdateState();
        }
        catch (Exception ex) { Note(ex.GetBaseException().Message, true); }
        finally { next = DateTime.Now.AddMinutes(1); busy = false; Toolbar.IsEnabled = true; Period.IsEnabled = true; }
    }
    void BuildHistory()
    {
        string? old = groups.ElementAtOrDefault(Drive.SelectedIndex)?.Disk.Key;
        var latest = history.Items.GroupBy(x => x.Host).ToDictionary(g => g.Key, g => g.Max(x => x.At));
        groups = history.Items.GroupBy(x => x.Key).Select(g => new Analysis(g, latest[g.Last().Host]))
            .OrderByDescending(a => a.Disk.Host != Environment.MachineName && (extra.Length > 0 || selected.Count > 0 || folders.Count > 0))
            .ThenByDescending(a => a.Smart.Count).ThenByDescending(a => a.Tests.Count).ToList();
        Drive.ItemsSource = groups.Select(a =>
        {
            var d = a.Disk;
            var suffix = d.Serial.Length > 0 ? "…" + d.Serial[^Math.Min(8, d.Serial.Length)..] : "без серийного №";
            return $"{d.Host}   /   {d.Model}   ·   {suffix}";
        }).ToList();
        Drive.SelectedIndex = groups.Count == 0 ? -1 : Math.Max(0, groups.FindIndex(a => a.Disk.Key == old));
        DrawHistory();
    }

    static TextBlock Label(string text, double size, Brush brush, bool strong = false) => new() { Text = text, FontSize = size, Foreground = brush, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text };
    void Card(Panel panel, string title, string value, Brush color, Plot? plot = null)
    {
        var layout = new DockPanel();
        var head = Label(title, 13, muted);
        DockPanel.SetDock(head, Dock.Top); layout.Children.Add(head);
        var number = Label(value, plot == null ? 20 : 17, color, true);
        DockPanel.SetDock(number, Dock.Top); layout.Children.Add(number);
        if (plot != null) { plot.Margin = new Thickness(0, 4, 0, 0); layout.Children.Add(plot); }
        panel.Children.Add(new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 9, 0), Child = layout });
    }
    void ShowMonitor()
    {
        bool any = sum.Drives.Count > 0;
        Stats.Children.Clear();
        Card(Stats, "Записано", any ? Bytes(sum.Write) : "—", Mint);
        Card(Stats, "Прочитано", any ? Bytes(sum.Read) : "—", Blue);
        Card(Stats, "Средняя запись", any ? Bytes(sum.Write / sum.Seconds) + "/с" : "—", Brush("#F2F5FA"));
        Card(Stats, "Пик записи", any ? Bytes(sum.Peak) + "/с" : "—", warm);
        Card(Stats, "Прогноз за год", any ? Bytes(sum.Write * 31536000d / sum.Seconds) : "—", Brush("#F2F5FA"));
        var source = disks.Select(d => (d.Info.Id, Name: $"{d.Index}  ·  {d.Info.Model}")).ToList();
        source.AddRange(sum.Drives.Where(d => !source.Any(s => s.Id == d.Id)).Select(d => (d.Id, "PD" + d.Name + " · архив")));
        Physical.ItemsSource = source.Select(s =>
        {
            var v = sum.Drives.FirstOrDefault(x => x.Id == s.Id);
            return new
            {
                Name = s.Name,
                Write = v == null ? "—" : Bytes(v.Write),
                Read = v == null ? "—" : Bytes(v.Read),
                Hour = sum.Since(s.Id, 1),
                Day = sum.Since(s.Id, 24),
                Peak = v == null ? "—" : Bytes(v.Peak) + "/с"
            };
        }).ToList();
        Physical.ToolTip = "Физические счётчики Windows. За час и сутки показана фактически наблюдавшаяся часть выбранного периода.";
        ShowLeaders();
        Hourly.PlotData(sum.Hourly.Select(p => ((DateTimeOffset)p.Hour, (double)p.Bytes)).ToArray(), histogram: true);
        Hourly.ToolTip = any ? string.Join("\n", sum.Hourly.TakeLast(24).Select(p => $"{p.Hour:dd.MM HH:mm}   {Bytes(p.Bytes)}")) : null;
        HourlyNote.Text = any ? $"Максимум  ·  {sum.Hourly.MaxBy(p => p.Bytes).Hour:dd.MM HH:mm}  ·  {Bytes(sum.Hourly.Max(p => p.Bytes))}" :
            "Запусти мониторинг. Первый интервал появится через минуту.";
    }
    void ShowLeaders()
    {
        Logical.Text = top == 3 ? "Физическая запись · ETW" : $"ТОП-20  ·  FileIO  {(sum.Data.Count > 0 ? Bytes(sum.Logical) : "")}";
        Logical.ToolTip = "FileIO — успешные запросы без paging I/O. System может выполнять отложенную запись. С PhysicalDisk не суммируется." +
            (sum.Data.Any(s => s.Limited) ? " Рейтинг приблизительный, сохранены лидеры каждой минуты." : "");
        var data = sum.Top(top);
        Leaders.ItemsSource = data.Select(p => new { Name = p.Key, Write = Bytes(p.Value) }).ToList();
        NoLeaders.Visibility = data.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void DrawHistory()
    {
        Charts.Children.Clear();
        var a = groups.ElementAtOrDefault(Drive.SelectedIndex);
        Compare.ItemsSource = a?.Rows;
        NoSmart.Visibility = a?.Rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        NoSmart.Text = "Нет доступных измерений.\nПеретащи сюда ZIP, JSON или MD.";
        if (a == null) { Verdict.Text = Advice.Text = Evidence.Text = ""; return; }
        Drive.ToolTip = a.Disk.Id;
        void Graph(string label, string key, string unit, Brush color, string? also = null)
        {
            var plot = new Plot();
            (DateTimeOffset t, double v)[] Points(string field) => a.All.Where(x => Analysis.Value(x, field) != null && x.Kind != "SESSION")
                .Select(x => (x.At, Analysis.Value(x, field)!.Value)).ToArray();
            var p = Points(key);
            var q = also == null ? [] : Points(also);
            plot.PlotData(p, q, color: color);
            plot.ToolTip = string.Join("\n", p.TakeLast(15).Select(x => $"{x.t:dd.MM HH:mm}  {x.v:0.###} {unit}" +
                (q.Any(y => y.t == x.t) ? $"  /  {q.First(y => y.t == x.t).v:0.##}" : "")));
            var value = p.Length == 0 ? "—" : key == "tbw" ? $"{p[^1].v:F3} ТБ" : $"{p[^1].v:0}" + (q.Length > 0 ? $" / {q[^1].v:0}" : "") + " " + unit;
            Card(Charts, label, value, color, plot);
        }
        Graph("Износ", "wear", "%", warm);
        Graph("Записано по SMART", "tbw", "ТБ", Mint);
        Graph("Запись / чтение", "write", "МБ/с", Mint, "read");
        var errorKey = new[] { "media", "05", "C5", "C6", "BB", "C7", "log" }.Where(k => a.Smart.Any(s => s.Get(k) != null))
            .OrderByDescending(k => a.Smart.Count > 1 && a.Smart[^1].Get(k) > a.Smart[0].Get(k)).FirstOrDefault() ?? "media";
        Graph(errorKey == "media" ? "Ошибки носителя" : "Ошибки · " + errorKey, errorKey, "", Blue);
        Verdict.Text = "●  " + a.State;
        Verdict.Foreground = Brush(new[] { "#BCC7D4", "#8DDFAC", "#F4D178", "#F6A269", "#FF8585" }[a.Level]);
        Advice.Text = a.Conclusion;
        Evidence.Text = $"SMART · {a.Smart.Count}     Тесты · {a.Tests.Count}\nΔ от предыдущего замера";
        if (a.Disk.Id.StartsWith("LOCAL#")) Evidence.Text += "\nНет устойчивого ID. Снимок изолирован.";
        Evidence.ToolTip = string.Join("\n", a.Smart.Where(s => s.Version != "").TakeLast(10).Select(s => $"WinDiag {s.Version}   ·   {Analysis.Day(s)}")
            .Concat(a.Tests.TakeLast(24).Select(s => $"{Analysis.Day(s)}   {s.Get("write"):F1} / {s.Get("read"):F1} МБ/с")));
    }

    async void ControlTask(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var action = sender == Start ? "--start" : sender == Stop ? "--stop" : "--remove";
        if (action == "--remove" && MessageBox.Show(this, "Остановить сбор и удалить задачу Windows? История и локальная копия EXE сохранятся.", "WriteWatch", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        busy = true; Toolbar.IsEnabled = false; Note("Управление задачей Windows…");
        try
        {
            var code = await Task.Run(() => Service.Request(action));
            if (code != 0) throw new IOException($"Команда завершилась с кодом {code}");
            Note(action == "--start" ? "Сбор запущен. Первая запись через минуту." : action == "--stop" ? "Мониторинг остановлен" : "Задача удалена");
        }
        catch (Exception ex) { Note(ex.Message, true); }
        finally { busy = false; Toolbar.IsEnabled = true; UpdateState(); }
        await Refresh(false, false, true);
    }
    async void ExportClicked(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var host = Tab2.IsChecked == true ? groups.ElementAtOrDefault(Drive.SelectedIndex)?.Disk.Host : null;
        bool hide = Anon.IsChecked == true;
        try
        {
            busy = true; Toolbar.IsEnabled = false;
            var file = await Task.Run(() => Report.Export(reports, history.Items, host == null || host == Environment.MachineName ? sum.Data : [], hide, host));
            Note("Сохранён  ·  " + file);
        }
        catch (Exception ex) { Note(ex.Message, true); }
        finally { busy = false; Toolbar.IsEnabled = true; }
    }
    void OpenReports(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(reports) { UseShellExecute = true }); } catch (Exception ex) { Note(ex.Message, true); }
    }
    void PickFiles(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Multiselect = true, Filter = "Отчёты|*.zip;*.json;*.md;*.log" };
        if (!busy && d.ShowDialog(this) == true) Import(d.FileNames);
    }
    void PickFolder(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Папка отчётов WinDiag · запомнить на этом ПК", Multiselect = true };
        if (!busy && d.ShowDialog(this) == true) Import(d.FolderNames);
    }
    void Dropped(object sender, DragEventArgs e)
    {
        if (!busy && e.Data.GetData(DataFormats.FileDrop) is string[] files) Import(files);
    }
    readonly HashSet<string> selected = new(StringComparer.OrdinalIgnoreCase);
    async void Import(string[] files)
    {
        try
        {
            foreach (var p in files)
            {
                if (Directory.Exists(p)) folders.Add(p);
                else if (new[] { ".zip", ".json", ".md", ".log" }.Contains(Path.GetExtension(p).ToLowerInvariant())) selected.Add(p);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
            Store.Save(settings, JsonSerializer.Serialize(folders));
            Tab2.IsChecked = true;
            await Refresh(true);
            if (groups.Count > 0) Drive.SelectedIndex = 0;
        }
        catch (Exception e) { Note(e.Message, true); }
    }
    void SelectTab(object sender, RoutedEventArgs e)
    {
        if (HistoryPage == null) return;
        bool monitor = sender == Tab1;
        MonitorPage.Visibility = monitor ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = monitor ? Visibility.Collapsed : Visibility.Visible;
        Period.Visibility = monitor ? Visibility.Visible : Visibility.Hidden;
        if (!monitor) Note("Перетащи ZIP, JSON или MD  ·  Папки WinDiag запоминаются на этом ПК");
        else Note("PhysicalDisk и FileIO не суммируются  ·  System может записывать данные из кэша");
        UpdateState();
    }
    async void PeriodChange(object sender, SelectionChangedEventArgs e)
    {
        if (Period.SelectedIndex < 0) return;
        hours = new[] { 1, 6, 12, 24, 72, 168, 168 }[Period.SelectedIndex];
        if (IsLoaded) await Refresh(false);
    }
    void RankChange(object sender, SelectionChangedEventArgs e) { top = Ranks.SelectedIndex; if (IsLoaded) ShowLeaders(); }
    void ShowHistory(object sender, SelectionChangedEventArgs e) => DrawHistory();
    async void RefreshClicked(object sender, RoutedEventArgs e) => await Refresh(true);
    void TitleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) Maximize(sender, e);
        else if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    void Quit(object sender, RoutedEventArgs e) => Close();
    void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
