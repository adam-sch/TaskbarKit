using System.Diagnostics;
using System.Globalization;

namespace TaskbarKit;

/// <summary>What the system card shows. <paramref name="Snapshot"/> is null until the first reading is in.</summary>
internal sealed record SystemModel(SystemSnapshot? Snapshot, string? Network, TimeSpan Uptime);

/// <summary>
/// The card under the panel's meter: the processor as a whole and core by
/// core, memory, network speed, and the apps using the most processor and the
/// most memory.
///
/// Reading every process takes Windows one to three milliseconds, so it is
/// done on a worker thread, once a second, and only while the card is open.
/// The first reading only sets a starting point, so a second follows a third
/// of a second later to give the card something to show.
/// </summary>
internal sealed class SystemCard(Func<string?> network) : Card
{
    private const int Rows = 5;

    private readonly ProcessSampler _sampler = new();
    private volatile SystemSnapshot? _latest;
    private volatile bool _open;
    private int _sampling;

    public override int RefreshMs => _latest == null ? 300 : 1000;

    public override void Opened()
    {
        _open = true;
        Sample();
    }

    public override void Closed()
    {
        _open = false;

        // A reading still under way gives the buffer back when it finishes.
        if (Interlocked.Exchange(ref _sampling, 1) == 0)
        {
            _sampler.Reset();
            Volatile.Write(ref _sampling, 0);
        }
    }

    // The card is drawn again when the reading arrives, not on the tick itself.
    public override bool Tick()
    {
        Sample();
        return false;
    }

    public override CardImage Render(float scale) =>
        Draw(new SystemModel(_latest, network(), TimeSpan.FromMilliseconds(Environment.TickCount64)), scale, OpenTaskManager);

    private void Sample()
    {
        if (Interlocked.Exchange(ref _sampling, 1) != 0)
            return;

        ThreadPool.UnsafeQueueUserWorkItem(static card =>
        {
            try
            {
                // A few rows over, to make up for the ones the card leaves out.
                if (card._open && card._sampler.Sample(Rows + 3) is { } snapshot)
                {
                    card._latest = snapshot;
                    card.Redraw?.Invoke();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Reading the system card's figures", ex);
            }
            finally
            {
                if (!card._open)
                    card._sampler.Reset();
                Volatile.Write(ref card._sampling, 0);
            }
        }, this, preferLocal: false);
    }

    private void OpenTaskManager()
    {
        Dismiss?.Invoke();
        try
        {
            Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Opening Task Manager", ex);
        }
    }

    // ---- Drawing ----------------------------------------------------------

    /// <param name="taskManager">Null for a picture that answers nothing.</param>
    public static CardImage Draw(SystemModel model, float scale, Action? taskManager)
    {
        var culture = CultureInfo.CurrentCulture;
        using var fonts = new CardFonts(scale);
        int pad = fonts.Px(20);
        int width = fonts.Px(362);
        int right = width - pad;
        int row = fonts.Px(26);
        int labelWidth = fonts.Px(78);
        int figure = fonts.Px(104);
        int thick = fonts.Px(6);

        using var c = new CardCanvas(width, fonts.Px(560), fonts);
        int y = c.Heading("System", "Up " + Span(model.Uptime));
        var now = model.Snapshot;
        c.BeginTile(y);
        y += fonts.Px(5);

        // ---- Processor ----------------------------------------------------

        int barLeft = pad + labelWidth;
        int barRight = right - figure;
        double cpu = (now?.CpuPercent ?? 0) / 100.0;
        c.TextRow("Processor", fonts.Body, pad, y, row, Theme.Ink2);
        c.Bar(barLeft, y + (row - thick) / 2, barRight - barLeft, thick, cpu, Level(cpu));
        c.TextRowRight(now != null ? $"{Math.Round(now.CpuPercent):0}%" : "…", fonts.Strong, right, y, row, Theme.Ink);
        y += row;

        // Each core as a small column that fills from the bottom.
        // Before the first reading the columns are drawn empty, so the card
        // is the same size when the figures arrive.
        var cores = now?.CoreLoads ?? new double[Math.Clamp(Environment.ProcessorCount, 1, 64)];
        if (cores.Length > 1)
        {
            // Up to 32 to a row; more than that go on further, shorter rows.
            int rows = (cores.Length + 31) / 32;
            int perRow = (cores.Length + rows - 1) / rows;
            int tall = fonts.Px(rows == 1 ? 26 : 18);
            int span = width - 2 * pad;
            float gap = Math.Max(2f, fonts.Px(3));
            float each = (span - gap * (perRow - 1)) / perRow;
            if (each >= 3f)
            {
                for (int i = 0; i < cores.Length; i++)
                {
                    float x = pad + i % perRow * (each + gap);
                    float rowTop = y + i / perRow * (tall + gap);
                    double load = Math.Clamp(cores[i], 0, 1);
                    c.Fill(new RectangleF(x, rowTop, each, tall), Theme.Track, fonts.Px(2));
                    float filled = (float)(tall * load);
                    if (filled >= 1f)
                        c.Fill(new RectangleF(x, rowTop + tall - filled, each, filled), Level(load), Math.Min(fonts.Px(2), filled / 2f));
                }

                y += rows * tall + (int)MathF.Ceiling((rows - 1) * gap) + fonts.Px(8);
            }
        }
        else
        {
            y += fonts.Px(2);
        }

        // ---- Memory and network -------------------------------------------

        double memory = now is { MemoryTotalBytes: > 0 } ? (double)now.MemoryUsedBytes / now.MemoryTotalBytes : 0;
        c.TextRow("Memory", fonts.Body, pad, y, row, Theme.Ink2);
        c.Bar(barLeft, y + (row - thick) / 2, barRight - barLeft, thick, memory, Level(memory));
        if (now != null)
        {
            string of = $" of {Gigabytes(now.MemoryTotalBytes)} GB";
            c.TextRowRight(of, fonts.Small, right, y + fonts.Px(1), row, Theme.Ink3);
            c.TextRowRight(Gigabytes(now.MemoryUsedBytes), fonts.Strong, right - CardFonts.Width(of, fonts.Small), y, row, Theme.Ink);
        }
        else
        {
            c.TextRowRight("…", fonts.Strong, right, y, row, Theme.Ink);
        }

        y += row;

        if (!string.IsNullOrEmpty(model.Network))
        {
            c.TextRow("Network", fonts.Body, pad, y, row, Theme.Ink2);
            c.TextRowRight(model.Network, fonts.Body, right, y, row, Theme.Ink);
            y += row;
        }

        y = c.EndTile(y + fonts.Px(5));

        // ---- The heaviest apps, by processor and by memory ------------------

        c.BeginTile(y);
        y += fonts.Px(9);

        int gutter = fonts.Px(18);
        int column = (width - 2 * pad - gutter) / 2;
        int second = pad + column + gutter;
        int line = fonts.Px(22);
        c.Label("Most processor", pad, y);
        int top = c.Label("Most memory", second, y);

        var byCpu = Apps(now?.TopCpu);
        var byMemory = Apps(now?.TopMemory);
        for (int i = 0; i < Rows; i++)
        {
            int rowTop = top + i * line;
            if (i < byCpu.Count)
            {
                var app = byCpu[i];
                bool idle = app.CpuPercent < 0.05;
                string value = idle ? "0%" : app.CpuPercent >= 10 ? $"{Math.Round(app.CpuPercent):0}%" : app.CpuPercent.ToString("0.0", culture) + "%";
                AppRow(c, app, value, pad, column, rowTop, line, idle ? Theme.Ink3 : Theme.Ink);
            }

            if (i < byMemory.Count)
                AppRow(c, byMemory[i], Size(byMemory[i].MemoryBytes), second, column, rowTop, line, Theme.Ink);
        }

        y = c.EndTile(top + Rows * line + fonts.Px(6));

        // ---- Counts and the way out ---------------------------------------

        // On the ground, in line with the title above and the tiles' edge.
        int edge = c.Edge;
        int side = fonts.Px(16);
        int tall2 = fonts.Px(30);
        int buttonWidth = CardFonts.Width("Task Manager", fonts.Body) + fonts.Px(28);
        if (now != null)
        {
            string counts = $"{now.ProcessCount.ToString("N0", culture)} processes  ·  {now.ThreadCount.ToString("N0", culture)} threads";
            c.TextRow(CardFonts.Fit(counts, fonts.Small, width - side - edge - buttonWidth - fonts.Px(10)), fonts.Small, side, y, tall2, Theme.Ink3);
        }

        c.Button("Task Manager", new Rectangle(width - edge - buttonWidth, y, buttonWidth, tall2), taskManager);
        y += tall2;

        return c.Finish(y + edge);
    }

    // The app's name, how many processes it is when more than one, and its figure at the right.
    private static void AppRow(CardCanvas c, ProcessLoad app, string value, int x, int width, int top, int height, Color ink)
    {
        var fonts = c.Fonts;
        int valueWidth = CardFonts.Width(value, fonts.Body);
        string count = app.Count > 1 ? $"×{app.Count}" : "";
        int countWidth = count.Length > 0 ? CardFonts.Width(count, fonts.Small) + fonts.Px(5) : 0;
        int room = width - valueWidth - fonts.Px(10) - countWidth;

        string name = CardFonts.Fit(app.Name, fonts.Body, room);
        c.TextRow(name, fonts.Body, x, top, height, ink == Theme.Ink ? Theme.Ink2 : Theme.Ink3);
        if (count.Length > 0)
            c.TextRow(count, fonts.Small, x + CardFonts.Width(name, fonts.Body) + fonts.Px(5), top + fonts.Px(1), height, Theme.Ink3);
        c.TextRowRight(value, fonts.Body, x + width, top, height, ink);
    }

    // What Task Manager leaves out of its own list is left out here.
    private static List<ProcessLoad> Apps(ProcessLoad[]? list) =>
        (list ?? []).Where(app => !app.Name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase)
            && !app.Name.Equals("Idle", StringComparison.OrdinalIgnoreCase)).Take(Rows).ToList();

    // Bars turn amber when what they measure is nearly used up.
    private static Color Level(double share) => share >= 0.85 ? Theme.Warm : Theme.Fill;

    private static string Gigabytes(long bytes) => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture);

    private static string Size(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.00", CultureInfo.CurrentCulture) + " GB"
        : (bytes / (double)(1L << 20)).ToString("0", CultureInfo.CurrentCulture) + " MB";

    private static string Span(TimeSpan time) =>
        time.TotalDays >= 1 ? $"{(int)time.TotalDays}d {time.Hours}h"
        : time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes}m"
        : $"{Math.Max(0, time.Minutes)}m";
}
