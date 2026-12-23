using System.Diagnostics;
using System.Globalization;

namespace TaskbarKit;

/// <summary>What the system card shows.</summary>
/// <param name="Snapshot">Null until the first reading is in.</param>
/// <param name="Graphics">
/// Null leaves the graphics card out. Until the first reading is in it only
/// says which figures to leave room for.
/// </param>
internal sealed record SystemModel(SystemSnapshot? Snapshot, GraphicsSnapshot? Graphics, string? Network, TimeSpan Uptime);

/// <summary>
/// The card under the panel's meter: the processor as a whole and core by
/// core, memory, the graphics card, network speed, and the apps using the most
/// processor and the most memory.
///
/// Reading every process takes Windows one to three milliseconds and the
/// graphics card about one, so it is done on a worker thread, once a second,
/// and only while the card is open.
/// The first reading only sets a starting point, so a second follows a third
/// of a second later to give the card something to show.
/// </summary>
internal sealed class SystemCard(Func<string?> network) : Card
{
    private const int Rows = 5;

    private readonly ProcessSampler _sampler = new();
    private readonly GraphicsSampler _graphics = new();

    // The last reading of the graphics card, kept from one opening to the
    // next: until the new one is in, it says which rows there will be, so the
    // card opens at the size it stays. Before the first ever, most PCs have one.
    private static volatile GraphicsSnapshot? _lastGraphics = new(0, 0, 1, 0);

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

        // On a worker thread too: closing the graphics card's counters takes
        // long enough to hold up the card that opens next.
        ThreadPool.UnsafeQueueUserWorkItem(static card => card.LetGo(), this, preferLocal: false);
    }

    // Gives everything back once the card is closed. A reading still under way
    // does it when it finishes.
    private void LetGo()
    {
        if (_open || Interlocked.Exchange(ref _sampling, 1) != 0)
            return;

        _sampler.Reset();
        _graphics.Reset();
        Interlocked.Exchange(ref _sampling, 0);
    }

    // The card is drawn again when the reading arrives, not on the tick itself.
    public override bool Tick()
    {
        Sample();
        return false;
    }

    public override CardImage Render(float scale) =>
        Draw(new SystemModel(_latest, _lastGraphics, network(), TimeSpan.FromMilliseconds(Environment.TickCount64)), scale, OpenTaskManager);

    private void Sample()
    {
        if (Interlocked.Exchange(ref _sampling, 1) != 0)
            return;

        ThreadPool.UnsafeQueueUserWorkItem(static card =>
        {
            try
            {
                if (!card._open)
                    return;

                // A few rows over, to make up for the ones the card leaves out.
                var snapshot = card._sampler.Sample(Rows + 3);
                var graphics = card._graphics.Sample();
                if (snapshot != null)
                {
                    _lastGraphics = graphics;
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
                Interlocked.Exchange(ref card._sampling, 0);
                card.LetGo();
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
        int row = fonts.Px(CardCanvas.RowDips);

        // The bars start clear of the longest label there is.
        const string videoMemory = "Video memory";
        int labelWidth = Math.Max(fonts.Px(78), model.Graphics is { HasMemory: true } ? CardFonts.Width(videoMemory, fonts.Body) + fonts.Px(12) : 0);
        int thick = fonts.Px(6);

        using var c = new CardCanvas(width, fonts.Px(620), fonts);
        int y = c.Heading("System", "Up " + Span(model.Uptime));
        var now = model.Snapshot;
        c.BeginTile(y);
        y += fonts.Px(5);

        // ---- Processor ----------------------------------------------------

        // The bars end just short of the widest figure, memory's. It is given
        // the room of a two-digit one, so the bars don't move as it changes.
        string of = now != null ? $" of {Gigabytes(now.MemoryTotalBytes)} GB" : "";
        string used = now != null ? Gigabytes(now.MemoryUsedBytes) : "";
        int ofWidth = CardFonts.Width(now != null ? of : " of 00.0 GB", fonts.Small);
        int figure = Math.Max(CardFonts.Width(used, fonts.Strong), CardFonts.Width("00.0", fonts.Strong)) + ofWidth + fonts.Px(14);

        int barLeft = pad + labelWidth;
        int barRight = right - figure;
        double cpu = (now?.CpuPercent ?? 0) / 100.0;
        c.TextRow("Processor", fonts.Body, pad, y, row, Theme.Ink2);
        c.Bar(barLeft, y + (row - thick) / 2, barRight - barLeft, thick, cpu, Theme.Load(cpu * 100));
        c.TextRowRight(now != null ? $"{Math.Round(now.CpuPercent):0}%" : "…", fonts.Strong, right, y, row, FigureInk(cpu));
        y += row;

        // Each core as a small column that fills from the bottom, quieter than
        // the bar above it until it has a load worth a look.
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
            int corner = fonts.Px(2);
            if (each >= 3f)
            {
                for (int i = 0; i < cores.Length; i++)
                {
                    float x = pad + i % perRow * (each + gap);
                    float rowTop = y + i / perRow * (tall + gap);
                    double load = Math.Clamp(cores[i], 0, 1);
                    c.Fill(new RectangleF(x, rowTop, each, tall), Theme.Track, corner);
                    float filled = (float)(tall * load);
                    if (filled >= 1f)
                        c.Fill(new RectangleF(x, rowTop + tall - filled, each, filled), CoreColour(load), Math.Min(corner, filled / 2f));
                }

                y += rows * tall + (int)MathF.Ceiling((rows - 1) * gap) + fonts.Px(8);
            }
        }
        else
        {
            y += fonts.Px(2);
        }

        // ---- Memory, the graphics card and network ------------------------

        void MemoryRow(string label, long usedBytes, long totalBytes)
        {
            double share = totalBytes > 0 ? (double)usedBytes / totalBytes : 0;
            c.TextRow(label, fonts.Body, pad, y, row, Theme.Ink2);
            c.Bar(barLeft, y + (row - thick) / 2, barRight - barLeft, thick, share, Theme.Load(share * 100));
            if (now != null)
            {
                string total = $" of {Gigabytes(totalBytes)} GB";
                int totalLeft = right - CardFonts.Width(total, fonts.Small);
                c.TextBeside(total, fonts.Small, fonts.Strong, totalLeft, y, row, Theme.Ink3);
                c.TextRowRight(Gigabytes(usedBytes), fonts.Strong, totalLeft, y, row, FigureInk(share));
            }
            else
            {
                c.TextRowRight("…", fonts.Strong, right, y, row, Theme.Ink);
            }

            y += row;
        }

        MemoryRow("Memory", now?.MemoryUsedBytes ?? 0, now?.MemoryTotalBytes ?? 0);

        if (model.Graphics is { } graphics)
        {
            if (graphics.LoadPercent != null || graphics.Temperature != null)
            {
                c.TextRow("Graphics", fonts.Body, pad, y, row, Theme.Ink2);
                int beside = right;
                if (graphics.LoadPercent is { } percent)
                {
                    double load = now != null ? percent / 100.0 : 0;
                    c.Bar(barLeft, y + (row - thick) / 2, barRight - barLeft, thick, load, Theme.Load(load * 100));
                    c.TextRowRight(now != null ? $"{Math.Round(percent):0}%" : "…", fonts.Strong, right, y, row, FigureInk(load));

                    // Clear of the widest load there is, so it holds still as the load changes.
                    beside -= CardFonts.Width("100%", fonts.Strong) + fonts.Px(10);
                }

                // Quiet like the other small print, and red from 90, where a
                // graphics card starts to slow itself down. In Celsius
                // everywhere, as Task Manager has it, so it says so.
                if (now != null && graphics.Temperature is { } degrees)
                {
                    string heat = $"{Math.Round(degrees):0} °C";
                    c.TextBeside(heat, fonts.Small, fonts.Strong, beside - CardFonts.Width(heat, fonts.Small), y, row, Theme.Load(degrees) == Theme.Alert ? Theme.Alert : Theme.Ink3);
                }

                y += row;
            }

            if (graphics.HasMemory)
                MemoryRow(videoMemory, now != null ? graphics.MemoryUsedBytes!.Value : 0, graphics.MemoryTotalBytes);
        }

        if (!string.IsNullOrEmpty(model.Network))
        {
            c.TextRow("Network", fonts.Body, pad, y, row, Theme.Ink2);
            c.TextRowRight(Speeds(model.Network), fonts.Body, right, y, row, Theme.Ink);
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
        c.Label("Top by processor", pad, y);
        int top = c.Label("Top by memory", second, y);

        var byCpu = Apps(now?.TopCpu);
        var byMemory = Apps(now?.TopMemory);
        if (now == null)
            c.TextRow("Reading…", fonts.Body, pad, top, line, Theme.Ink3);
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
        int tall2 = fonts.Px(CardCanvas.ButtonDips);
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
            c.TextBeside(count, fonts.Small, fonts.Body, x + CardFonts.Width(name, fonts.Body) + fonts.Px(5), top, height, Theme.Ink3);
        c.TextRowRight(value, fonts.Body, x + width, top, height, ink);
    }

    // What Task Manager leaves out of its own list is left out here.
    private static List<ProcessLoad> Apps(ProcessLoad[]? list) =>
        (list ?? []).Where(app => !app.Name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase)
            && !app.Name.Equals("Idle", StringComparison.OrdinalIgnoreCase)).Take(Rows).ToList();

    // A figure is only coloured once there is next to nothing left.
    private static Color FigureInk(double share) => Theme.Load(share * 100) == Theme.Alert ? Theme.Alert : Theme.Ink;

    // A wall of green would say nothing, so an easy core is a dimmed one. One
    // core that is full is an everyday thing while the rest have room, so it
    // is amber, and red is left to the processor as a whole.
    private static Color CoreColour(double load) => Theme.Load(load * 100) == Theme.Calm ? CalmCore : Theme.Warm;

    private static readonly Color CalmCore = Theme.Blend(Theme.Track, Theme.Calm, 0.6);

    /// <summary>
    /// The panel's short speeds with their units written out: "1.2M" is
    /// "1.2 MB/s" here, where there is room to say it.
    /// </summary>
    internal static string Speeds(string brief) => brief.Replace("K", " KB/s").Replace("M", " MB/s");

    private static string Gigabytes(long bytes) => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture);

    private static string Size(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.00", CultureInfo.CurrentCulture) + " GB"
        : (bytes / (double)(1L << 20)).ToString("0", CultureInfo.CurrentCulture) + " MB";

    private static string Span(TimeSpan time) =>
        time.TotalDays >= 1 ? $"{(int)time.TotalDays}d {time.Hours}h"
        : time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes}m"
        : $"{Math.Max(0, time.Minutes)}m";
}
