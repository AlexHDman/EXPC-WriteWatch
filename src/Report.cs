namespace WriteWatch;

public class Summary
{
    public List<Slice> Data;
    public List<Traffic> Drives;
    public List<(DateTime Hour, long Bytes)> Hourly;
    public double Seconds, Peak;
    public long Write, Read, Logical;
    public static string Bytes(double n) => n switch
    {
        >= 1e12 => $"{n / 1e12:N2} ТБ",
        >= 1e9 => $"{n / 1e9:N2} ГБ",
        >= 1e6 => $"{n / 1e6:N1} МБ",
        >= 1000 => $"{n / 1000:N1} КБ",
        _ => $"{n:N0} Б"
    };
    public Summary(List<Slice> slices)
    {
        Data = slices;
        Seconds = Data.Sum(s => s.Seconds);
        Drives = Data.SelectMany(s => s.Drives).GroupBy(d => d.Id).Select(g => new Traffic(g.Last().Name, g.Key, g.Sum(d => d.Write), g.Sum(d => d.Read), g.Max(d => d.Peak))).ToList();
        Write = Drives.Sum(d => d.Write); Read = Drives.Sum(d => d.Read); Logical = Data.Sum(s => s.Logical);
        Peak = Data.Select(s => s.Peak).DefaultIfEmpty().Max();
        Hourly = Data.GroupBy(s => { var t = s.End.LocalDateTime.AddSeconds(-s.Seconds / 2); return t.Date.AddHours(t.Hour); })
            .Select(g => (g.Key, g.SelectMany(s => s.Drives).Sum(d => d.Write))).ToList();
    }
    public List<KeyValuePair<string, long>> Top(int i) => Data.SelectMany(s => i switch { 0 => s.Processes, 1 => s.Files, 2 => s.Dirs, _ => s.DiskEtw })
        .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(g => new KeyValuePair<string, long>(g.Key, g.Sum(p => p.Value)))
        .OrderByDescending(p => p.Value).Take(20).ToList();
    public string Since(string id, int hours)
    {
        var a = Data.Where(s => s.End > DateTimeOffset.Now.AddHours(-hours)).SelectMany(s => s.Drives).Where(d => d.Id == id).ToList();
        return a.Count > 0 ? Bytes(a.Sum(d => d.Write)) : "—";
    }
}

public static class Report
{
    public static string Export(string folder, List<Shot> items, List<Slice> slices, bool hide, string? targetHost = null)
    {
        Directory.CreateDirectory(folder);
        string host = targetHost ?? Environment.MachineName;
        var history = items.Where(s => s.Host.Equals(host, StringComparison.OrdinalIgnoreCase)).OrderBy(s => s.At).ToList();
        var now = DateTimeOffset.Now;
        string safe = string.Concat(host.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (safe.Length > 80) safe = safe[..80];
        string stem = Path.Combine(folder, $"{safe}_{now:dd-MM-yy_HH-mm}");
        string file = stem + ".md";
        for (int i = 2; File.Exists(file); i++) file = stem + $"_{i}.md";
        var b = new StringBuilder();
        static string Clean(string s) => s.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ').Replace('<', '‹').Replace('>', '›').Replace((char)96, '\'');
        void Line(string line = "") => b.AppendLine(line);
        Line($"# EXPC WriteWatch 0.1.0-beta · {Clean(host)}");
        Line($"\n{now:dd.MM.yyyy HH:mm:ss zzz}  ");
        if (host == Environment.MachineName)
        {
            string os = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
            Line($"{os} x64 · {Environment.ProcessorCount} логических CPU · доступно системе {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824d:F1} ГиБ");
        }
        else Line("Источники · импорт WinDiag / WriteWatch.");
        Line("\n## Состояние накопителей");
        var block = new List<Shot>();
        foreach (var g in history.GroupBy(s => s.Key))
        {
            var a = new Analysis(g, history[^1].At);
            var d = a.Disk;
            Line($"\n### {Clean(d.Model)} · {(g.Max(s => s.Size) > 0 ? Summary.Bytes(g.Max(s => s.Size)) : "ёмкость неизвестна")} · {Clean(d.Serial != "" ? d.Serial : d.Id)}");
            Line($"\n**{a.State}**. {a.Conclusion}");
            if (a.Rows.Count > 0)
            {
                Line("\nПоказатель|Первый|Предыдущий|Последний|Δ");
                Line("---|---:|---:|---:|---:");
                foreach (var r in a.Rows) Line($"{r.Name}|{r.First}|{r.Prev}|{r.Last}|{r.Delta}");
            }
            if (g.Last().Kind == "DISK") Line("\nСвежий SMART недоступен. Паспорт подтверждает только наличие устройства.");
            block.AddRange(g.GroupBy(s => s.Kind).Select(x => x.Last()).Where(s => s.Kind != "SESSION" || a.Smart.Count == 0));
        }
        if (history.Count == 0) Line("\nНет доступных снимков. Проверьте доступ к WMI.");
        var sum = new Summary(slices);
        Line("\n## Нагрузка за период");
        if (slices.Count == 0) Line("\nМинутных интервалов нет. Объём записи и рейтинги пока неизвестны.");
        else
        {
            Line($"\n{slices[0].End.AddSeconds(-slices[0].Seconds):dd.MM.yy HH:mm} — {slices[^1].End:dd.MM.yy HH:mm}, измерено {sum.Seconds:N0} с.");
            Line($"\nPhysicalDisk · запись {Summary.Bytes(sum.Write)}, чтение {Summary.Bytes(sum.Read)}, в среднем {Summary.Bytes(sum.Write / sum.Seconds)}/с.");
            foreach (var d in sum.Drives) Line($"- PD{d.Name} · запись {Summary.Bytes(d.Write)}, чтение {Summary.Bytes(d.Read)}, пик {Summary.Bytes(d.Peak)}/с");
            Line($"\nFileIO · запросы записи {Summary.Bytes(sum.Logical)}. Потери ETW {slices.Sum(s => s.Lost)}.");
            for (int i = 0; i < 3; i++)
            {
                Line("\n### ТОП-20 · " + new[] { "процессы", "файлы", "каталоги" }[i]);
                foreach (var (k, v) in sum.Top(i))
                {
                    var text = i > 0 && hide ? "#" + History.Fingerprint(k) : Clean(k);
                    Line($"- {Summary.Bytes(v)} · {text[..Math.Min(text.Length, 132)]}");
                }
            }
        }
        Line("\n## Ограничения");
        Line("\n- PhysicalDisk отражает операции Windows на устройстве, включая отложенную запись. Счётчик NAND недоступен.");
        Line("- FileIO показывает размер успешно завершённых запросов без paging I/O. Отказы и служебные повторы исключены. Слои не складываются.");
        if (slices.Count > 0) Line($"- Вне рейтингов · paging {Summary.Bytes(slices.Sum(s => s.Paging))}, отклонено {Summary.Bytes(slices.Sum(s => s.Rejected))}, без пары {slices.Sum(s => s.Unpaired)}.");
        Line("- System может сбрасывать кэш. Первичный процесс при этом неизвестен. Пути и PID бывают недоступны.");
        Line("- Для рейтингов сохраняются до 100 лидеров каждого типа за минуту. Итоговые позиции приблизительны. Пик измеряется по интервалам около 5 с.");
        Line("- SMART зависит от контроллера и прав доступа. Прочерк означает отсутствие замера. Δ считается от предыдущего замера.");
        Line("- 1 Data Unit = 512 000 байт. ТБ и МБ десятичные. Среднее SMART рассчитано по фактическому времени снимков.");
        Line("- Разовая просадка, возраст и большой объём записи сами по себе не подтверждают неисправность.");
        Line("\n## Снимок для импорта\n\n\u0060\u0060\u0060writewatch-v1");
        var json = JsonSerializer.Serialize(block);
        if (targetHost != null && targetHost != Environment.MachineName)
        {
            var archive = JsonSerializer.Serialize(history);
            if (Encoding.UTF8.GetByteCount(b.ToString()) + archive.Length < 29500) json = archive;
        }
        Line(json); Line("\u0060\u0060\u0060");
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(b.ToString());
        return file;
    }
}
