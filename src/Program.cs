using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace WriteWatch;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        try
        {
            if (args is ["--collector"]) return Service.Collect();
            if (args.Length > 0 && args[0] is "--start" or "--stop" or "--remove") { Service.Control(args[0]); return 0; }
            var app = new Application();
            return app.Run(new MainWindow(args.Where(p => !p.StartsWith("--")).ToArray()) { ShowActivated = !args.Contains("--no-focus") });
        }
        catch (Exception e)
        {
            if (!args.Contains("--collector") && !args.Contains("--quiet") && Environment.UserInteractive)
                MessageBox.Show(e.GetBaseException().Message, "EXPC WriteWatch · Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
    }
}

public class Plot : FrameworkElement
{
    public static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    public static readonly Brush Mint = Brush("#79DDD0"), Blue = Brush("#8EBAFF");
    (DateTimeOffset t, double v)[] first = [], second = [];
    bool bars;
    Brush line = Mint;
    public void PlotData((DateTimeOffset, double)[] a, (DateTimeOffset, double)[]? b = null, bool histogram = false, Brush? color = null)
    {
        first = a; second = b ?? []; bars = histogram; line = color ?? Mint;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth - 8, h = ActualHeight - 9;
        if (w < 5 || h < 5) return;
        var all = first.Concat(second).ToArray();
        var grid = new Pen(Brush("#44515F"), .65);
        foreach (var n in new[] { 0, .5, 1 }) dc.DrawLine(grid, new Point(4, 4 + n * h), new Point(w + 4, 4 + n * h));
        if (all.Length == 0) return;
        double min = bars ? 0 : all.Min(x => x.v), max = all.Max(x => x.v);
        long start = all.Min(x => x.t.UtcTicks), end = all.Max(x => x.t.UtcTicks);
        double bw = bars ? Math.Min(32, w / Math.Max(1, 1 + (end - start) / (double)TimeSpan.TicksPerHour) * .7) : 0;
        Point Pos((DateTimeOffset t, double v) p) => new(4 + (start == end ? w / 2 : bw / 2 + (w - bw) * (p.t.UtcTicks - start) / (end - start)), 4 + (min == max ? h * .5 : h * (max - p.v) / (max - min)));
        void Draw((DateTimeOffset t, double v)[] a, Brush brush)
        {
            if (a.Length == 0) return;
            var pen = new Pen(brush, 2) { LineJoin = PenLineJoin.Round };
            Point? last = null;
            foreach (var entry in a)
            {
                var p = Pos(entry);
                if (bars) dc.DrawRoundedRectangle(brush, null, new Rect(p.X - bw / 2, p.Y, bw, Math.Max(1, h + 4 - p.Y)), 2, 2);
                else
                {
                    if (last.HasValue) dc.DrawLine(pen, last.Value, p);
                    if (a.Length < 32 || entry.Equals(a[^1])) dc.DrawEllipse(brush, null, p, 2.8, 2.8);
                }
                last = p;
            }
        }
        Draw(first, line); Draw(second, Blue);
    }
}
