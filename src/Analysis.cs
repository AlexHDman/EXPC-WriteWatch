namespace WriteWatch;

public record Row(string Name, string First, string Prev, string Last, string Delta, string Hint);
public class Analysis
{
    public static readonly Dictionary<string, string> Labels = new()
    {
        ["hours"] = "Наработка, ч",
        ["wear"] = "Износ, %",
        ["tbw"] = "Запись, ТБ",
        ["tbr"] = "Чтение, ТБ",
        ["spare"] = "Резерв, %",
        ["threshold"] = "Порог резерва, %",
        ["unsafe"] = "Аварийные отключения",
        ["media"] = "Ошибки носителя",
        ["log"] = "Записи журнала ошибок",
        ["critical"] = "Critical Warning",
        ["cycles"] = "Циклы питания",
        ["temp"] = "Температура, °C",
        ["duw"] = "Data Units Written",
        ["dur"] = "Data Units Read",
        ["04"] = "04 · Пуски и остановки",
        ["05"] = "05 · Переназначено",
        ["09"] = "09 · Наработка (RAW)",
        ["BB"] = "BB · Неисправимые",
        ["BC"] = "BC · Тайм-ауты",
        ["C0"] = "C0 · Аварийные парковки",
        ["C1"] = "C1 · Парковки",
        ["C5"] = "C5 · Нестабильные",
        ["C6"] = "C6 · Неисправимые",
        ["C7"] = "C7 · CRC",
        ["E7"] = "E7 · Ресурс (RAW)",
        ["E8"] = "E8 · Резерв (RAW)",
        ["E9"] = "E9 · Износ (RAW)",
        ["CA"] = "CA · Ресурс (RAW)",
        ["AD"] = "AD · Износ (RAW)",
        ["B1"] = "B1 · Износ (RAW)",
        ["read"] = "Чтение, МБ/с",
        ["write"] = "Запись, МБ/с",
        ["stable"] = "Повторный тест"
    };
    public List<Shot> All, Smart, Tests;
    public Shot Disk;
    public List<Row> Rows = [];
    public int Level;
    public string State => new[] { "Мало данных", "Стабильно", "Наблюдение", "Подозрительная динамика", "Критично" }[Level];
    public List<string> Notes = [];
    public double? GbDay;
    public string Conclusion => string.Join(" ", Notes);
    public static string Day(Shot s) => s.At.ToString("dd.MM.yy HH:mm");
    public static double? Value(Shot s, string k) => k switch
    {
        "tbw" => s.Get("duw") * 0.000000512,
        "tbr" => s.Get("dur") * 0.000000512,
        _ => s.Get(k)
    };
    public Analysis(IEnumerable<Shot> group, DateTimeOffset? hostLatest = null)
    {
        All = group.OrderBy(s => s.At).ToList();
        Disk = All.Last();
        Smart = All.Where(s => s.Kind == "SMART").ToList();
        Tests = All.Where(s => s.Kind == "TEST").ToList();
        var sessions = All.Where(s => s.Kind == "SESSION").ToList();
        var last = Smart.LastOrDefault();
        var nvme = Smart.Any(s => s.M.ContainsKey("duw") || s.M.ContainsKey("critical"));
        Level = Smart.Count >= 2 && Smart.TakeLast(2).All(s => s.Get("media") == 0 || s.Get("05") == 0 && s.Get("C5") == 0 && s.Get("C6") == 0) ? 1 : 0;
        void Note(int level, string text) { Level = Math.Max(Level, level); Notes.Add(text); }
        static T? Prev<T>(List<T> a) where T : class => a.Count > 1 ? a[^2] : null;
        Row Dates(string name, List<Shot> a) => new(name, Day(a[0]), a.Count > 1 ? Day(a[^2]) : "—", Day(a[^1]), "—", "Фактическое время замера");
        if (Smart.Count > 0) Rows.Add(Dates("SMART · дата", Smart));
        var comparable = Tests.Where(s => s.Profile == Tests[^1].Profile).ToList();
        foreach (var (key, label) in Labels)
        {
            bool test = key is "read" or "write" or "stable";
            var a = test ? comparable : Smart;
            if (key == "stable") a = Tests.Where(s => s.Role.Contains("retest")).ToList();
            if (key is "media" or "log" && !Smart.Any(s => s.Get(key) != null)) a = sessions;
            if (a.Count == 0) continue;
            if (!a.Any(s => Value(s, key) != null) && !(nvme && !test && key.Length > 2)) continue;
            if (key == "read") Rows.Add(Dates("Тест · дата", a));
            string Format(Shot? s) => s != null && Value(s, key) is double v ?
                key == "stable" ? v == 1 ? "Успешно" : "Нестабильно" : v.ToString(key is "tbw" or "tbr" ? "F3" : test ? "N1" : "0") : "—";
            double? delta = Prev(a) is Shot p ? Value(a[^1], key) - Value(p, key) : null;
            Rows.Add(new(label, Format(a[0]), Format(Prev(a)), Format(a[^1]), delta?.ToString("+0.###;-0.###;0") ?? "—",
                $"Последний минус предыдущий · {Day(a[^1])}"));
            if (key is "media" or "05" or "C5" or "C6" or "BB" or "C7" or "log")
            {
                if (delta > 0) Note(key is "C7" or "log" ? 2 : 3, $"Рост «{label}» на {delta}.");
                else if (Value(a[^1], key) > 0 && key != "log") Note(2, $"{label} · {Format(a[^1])}.");
            }
        }
        if (last == null) Note(0, "Полного SMART нет.");
        else
        {
            if (Disk.Kind == "DISK" && Disk.At > last.At)
            {
                Level = 0;
                Note(0, $"Сейчас доступен только паспорт. SMART от {Day(last)}.");
            }
            if (last.Get("critical") > 0) Note(4, $"Контроллер сообщает Critical Warning {last.Get("critical")}.");
            if (last.Get("spare") <= last.Get("threshold")) Note(2, $"Резерв {last.Get("spare")}% при пороге {last.Get("threshold")}%.");
            if (Smart.Count < 2) Note(0, "Один снимок SMART. Динамика неизвестна.");
            if (Disk.Kind != "DISK" && hostLatest?.Date > last.At.Date) Note(0, $"В последней диагностике ПК нет свежего SMART. Данные от {Day(last)}.");
            if (last.Get("wear") > Smart[0].Get("wear") && last.Get("media") == 0 && last.Get("critical") == 0) Note(0, "Естественный износ без ошибок носителя.");
            var writes = Smart.Where(s => s.Get("duw") != null).ToList();
            if (writes.Count > 1)
            {
                if (writes.Zip(writes.Skip(1)).Any(x => x.First.Get("duw") > x.Second.Get("duw"))) Note(2, "Снижение счётчика записи. Среднее недостоверно.");
                else if ((writes[^1].At - writes[0].At).TotalHours >= 1)
                {
                    GbDay = (writes[^1].Get("duw") - writes[0].Get("duw")) * 0.000512 / (writes[^1].At - writes[0].At).TotalDays;
                    bool heavy = GbDay >= Math.Max(50, All.Max(s => s.Size) / 1e9 * 0.15);
                    Note(heavy ? 2 : 0, $"{(heavy ? "Повышенная нагрузка" : "Запись")} · {GbDay:F1} ГБ/сут.");
                }
            }
        }
        if (Tests.Count > 0) Note(0, $"Тесты с {Tests[0].At:dd.MM.yy}.");
        foreach (string k in new[] { "write", "read" })
        {
            var runs = comparable.Where(s => s.Get(k) > 0).ToList();
            string dir = k == "write" ? "записи" : "чтения";
            if (runs.Count < 3) continue;
            double baseline = runs.Take(runs.Count - 2).Select(s => s.M[k]).Order().ElementAt((runs.Count - 2) / 2);
            if (runs.TakeLast(2).All(s => s.M[k] < baseline * .7) && runs[^1].At.Date != runs[^2].At.Date)
                Note(3, $"Устойчивое падение скорости {dir} относительно {baseline:F0} МБ/с.");
            else if (runs[^1].M[k] < baseline * .7) Note(2, $"Одна просадка {dir}, нужен повтор.");
            var dip = runs.Skip(1).SkipLast(1).Where(s => s.M[k] < baseline * .7 && runs.Any(t => t.At > s.At && t.M[k] >= baseline * .85)).MinBy(s => s.M[k]);
            if (dip != null) Note(0, $"{dip.At:dd.MM} временная просадка {dir} до {dip.M[k]:F0} МБ/с, скорость восстановилась.");
        }
        if (Tests.LastOrDefault(s => s.Role.Contains("retest")) is Shot repeat)
            Note(repeat.Get("stable") == 1 ? 0 : 2, $"{repeat.At:dd.MM} повтор {(repeat.Get("stable") == 1 ? "успешен" : "без подтверждения стабильности")}.");
        if (Notes.Count == 0) Note(0, Level == 1 ? "Рост ошибок не обнаружен." : "Недостаточно сопоставимых данных.");
    }
}
