using System.Diagnostics;
using System.Globalization;
using System.Drawing.Imaging;

namespace TaskbarKit;

/// <summary>What the launcher card needs from the rest of the app.</summary>
internal sealed class LauncherHost
{
    public required Func<LauncherConfig> Config { get; init; }

    /// <summary>Changes the launcher's settings, saves them and puts them to use.</summary>
    public required Action<Action<LauncherConfig>> Edit { get; init; }

    /// <summary>Keeps the card open, or lets it go again, while a window of its own is up.</summary>
    public Action<bool> Hold { get; init; } = _ => { };

    /// <summary>Shows a menu at a point on screen and keeps the card open under it.</summary>
    public required Action<ContextMenuStrip, Point> ShowMenu { get; init; }

    /// <summary>Opens the settings window on the launcher's page.</summary>
    public required Action OpenSettings { get; init; }

    /// <summary>Says that something went wrong.</summary>
    public required Action<string> Problem { get; init; }

    /// <summary>The apps on the taskbar the cursor was last on, pinned and running.</summary>
    public required Func<IReadOnlyList<TaskButton>> TaskbarApps { get; init; }
}

/// <summary>What the card shows of one item.</summary>
internal sealed record LauncherCell(string Name, string Target, bool Running, Bitmap? Icon);

/// <summary>A line of the card that opens something: its words, and a quieter note at the right.</summary>
internal sealed record LauncherRow(string Name, string Note, string Target);

/// <summary>What the card shows of one group. The Claude section has lines under its icons as well.</summary>
internal sealed record LauncherSection(string Name, string? Hotkey, IReadOnlyList<LauncherCell> Cells, IReadOnlyList<LauncherRow>? Rows = null);

/// <summary>
/// The launcher: a tile for each group, with an icon for each thing in it. A
/// click starts one, "Start all" starts whatever in the group isn't running
/// yet, and a right-click on an item or a group's name edits it. Icons and
/// which apps are running are read on a pool thread while the card is open,
/// and let go of when it closes.
/// </summary>
internal sealed class LauncherCard(LauncherHost host) : Card
{
    private readonly LauncherHost _host = host;
    // Icons across a group. More of them, on a wider card, when the groups
    // would otherwise make the card taller than the screen.
    private const int UsualColumns = 4;
    private const int MostColumns = 6;
    private const int MostClaudeRows = 5;

    private readonly object _gate = new();
    private readonly Dictionary<string, Bitmap?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);
    private List<ClaudeLink>? _claude;
    private List<ClaudeLink> _claudeRecent = [];
    private int _iconSize;
    private int _reading;
    private bool _closed;

    // What a running copy of each item is known by. Only the reading touches it.
    private readonly Dictionary<string, LaunchIdentity?> _identities = new(StringComparer.OrdinalIgnoreCase);

    // How far down a card too tall for the screen has been moved, in pixels.
    private int _scroll;

    // The group whose "Close all" has been pressed once and waits for a second press.
    private LauncherGroupConfig? _closing;
    private long _closingAt;

    // How long it waits. A press long after the question is not an answer to it.
    private const long SureMs = 4000;

    // Which apps are running is looked at again every couple of seconds.
    public override int RefreshMs => 2000;

    public override bool Tick()
    {
        Read();
        if (_closing == null || Environment.TickCount64 - _closingAt < SureMs)
            return false;

        _closing = null;
        return true;
    }

    public override void Closed()
    {
        lock (_gate)
        {
            _closed = true;
            foreach (var icon in _icons.Values)
                icon?.Dispose();
            _icons.Clear();
        }
    }

    public override CardImage Render(float scale)
    {
        var config = _host.Config();
        using var fonts = new CardFonts(scale);
        int size = IconSize(fonts);
        if (_iconSize != size)
        {
            _iconSize = size;
            Read();
        }

        List<LauncherSection> sections;
        LauncherSection? claude = null;
        lock (_gate)
        {
            sections = config.Groups.Select(group => new LauncherSection(group.Name, group.Hotkey,
                group.Items.Select(item => Cell(Launcher.NameOf(item), item.Target)).ToList())).ToList();
            if (config.ShowClaude && _claude is { Count: > 0 } links)
            {
                claude = new LauncherSection("Claude", null, links.Select(link => Cell(link.Name, link.Target)).ToList(),
                    _claudeRecent.Select(link => new LauncherRow(link.Name, link.When is { } when ? Ago(when.ToLocalTime(), DateTime.Now, CultureInfo.CurrentCulture) : "", link.Target)).ToList());
            }
        }

        // As narrow as fits the screen the cursor is on, top to bottom; a
        // little wider when it doesn't, and past that the wheel moves it.
        int room = Math.Max(fonts.Px(240), Screen.FromPoint(Cursor.Position).WorkingArea.Height - fonts.Px(24));
        int columns = UsualColumns;
        while (columns < MostColumns && HeightOf(sections, claude, columns, fonts) > room)
            columns += 2;

        var whole = Draw(sections, claude, scale, this, _closing is { } closing ? config.Groups.IndexOf(closing) : -1, columns);
        if (whole.Bitmap.Height <= room)
        {
            _scroll = 0;
            return whole;
        }

        return Window(whole, room, fonts.Px(72), fonts.Px(3));

        LauncherCell Cell(string name, string target) =>
            new(name, target, _running.Contains(target), _icons.GetValueOrDefault(Launcher.Resolve(target)));
    }

    // The stretch that is in view of a card too tall for the screen. The
    // wheel moves it, and a thin bar at the right says where it is.
    private CardImage Window(CardImage whole, int room, int step, int bar)
    {
        using (whole)
        {
            int width = whole.Bitmap.Width;
            int most = whole.Bitmap.Height - room;
            _scroll = Math.Clamp(_scroll, 0, most);
            int top = _scroll;

            var bitmap = new Bitmap(width, room, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.DrawImage(whole.Bitmap, new Rectangle(0, 0, width, room), new Rectangle(0, top, width, room), GraphicsUnit.Pixel);
                int thumb = Math.Max(bar * 8, (int)((long)room * room / whole.Bitmap.Height));
                int y = (int)((long)(room - thumb) * top / most);
                using var brush = new SolidBrush(Theme.Ink3);
                using var shape = CardCanvas.Rounded(new RectangleF(width - bar - 1, y, bar, thumb), bar / 2f);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillPath(brush, shape);
            }

            var view = new Rectangle(0, 0, width, room);
            var hits = new List<CardHit>(whole.Hits.Count + 1)
            {
                // Under every other place, and the only one with a wheel.
                new(view, Wheel: notches => _scroll = Math.Clamp(_scroll - notches * step, 0, most)),
            };

            foreach (var hit in whole.Hits)
            {
                var box = hit.Bounds;
                box.Offset(0, -top);
                var seen = Rectangle.Intersect(box, view);

                // A place mostly out of view is not one to click.
                if (seen.Height * 2 > box.Height)
                    hits.Add(hit with { Bounds = seen });
            }

            return new CardImage(bitmap, hits);
        }
    }

    private static int IconSize(CardFonts fonts) => fonts.Px(28);

    /// <summary>Waits for the reading in hand to end, for a picture of the finished card. Not for the app itself.</summary>
    public void Settle(int milliseconds)
    {
        var timer = Stopwatch.StartNew();
        while (Volatile.Read(ref _reading) != 0 && timer.ElapsedMilliseconds < milliseconds)
            Thread.Sleep(20);
    }

    /// <summary>
    /// How long ago, in a word or two. Yesterday is the day before this one,
    /// not any time a day and a bit ago, and a date is in the user's order.
    /// </summary>
    internal static string Ago(DateTime then, DateTime now, CultureInfo culture)
    {
        var gone = now - then;
        if (gone < TimeSpan.FromMinutes(2))
            return "Now";
        if (gone < TimeSpan.FromHours(1))
            return $"{(int)gone.TotalMinutes} min ago";

        int days = (now.Date - then.Date).Days;
        return days switch
        {
            <= 0 => $"{(int)gone.TotalHours} h ago",
            1 => "Yesterday",
            < 7 => $"{days} days ago",
            _ => then.ToString(culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), culture),
        };
    }

    /// <summary>
    /// Draws the card. With no <paramref name="card"/> it is a picture only,
    /// for the previews.
    /// </summary>
    public static CardImage Draw(IReadOnlyList<LauncherSection> sections, LauncherSection? claude, float scale, LauncherCard? card = null, int closing = -1, int columns = UsualColumns)
    {
        using var fonts = new CardFonts(scale);
        int width = fonts.Px(32 + 80 * columns);
        int pad = fonts.Px(8);
        int headerHeight = fonts.Px(34);
        int cellHeight = fonts.Px(CellDips);
        int icon = IconSize(fonts);

        using var c = new CardCanvas(width, HeightOf(sections, claude, columns, fonts) + fonts.Px(60), fonts);
        int y = c.Heading("Launcher", sections.Count > 0 ? "Right-click to change" : null);
        int inner = width - 2 * c.Edge - 2 * pad;
        int cellWidth = inner / columns;
        int left = c.Edge + pad;

        if (sections.Count == 0)
        {
            // Nothing set up yet: say what this is for and how to begin.
            c.BeginTile(y);
            int line = fonts.LineHeight(fonts.Body);
            int at = y + fonts.Px(12);
            c.Text("No groups yet", fonts.Strong, left + fonts.Px(4), at, Theme.Ink);
            at += fonts.LineHeight(fonts.Strong) + fonts.Px(4);
            foreach (string text in CardFonts.Wrap("Put the apps you open together in a group: start one with a click, or all of them at once.", fonts.Body, inner - fonts.Px(8), 3))
            {
                c.Text(text, fonts.Body, left + fonts.Px(4), at, Theme.Ink2);
                at += line;
            }

            y = c.EndTile(at + fonts.Px(12));
        }

        for (int index = 0; index < sections.Count; index++)
        {
            var section = sections[index];
            var group = card?.GroupAt(index);
            c.BeginTile(y);

            // The group's name, how much of it is running, and its buttons.
            int running = section.Cells.Count(cell => cell.Running);
            var header = new Rectangle(c.Edge, y, width - 2 * c.Edge, headerHeight);
            string name = section.Name.Length > 0 ? section.Name : "Group";
            int right = header.Right - pad;

            // Adding has the place after the last item, where the last row
            // has one to spare, and otherwise a small button up here: a row
            // for it alone would be mostly empty.
            bool addAbove = AddsAbove(section.Cells.Count, columns);

            int buttonHeight = fonts.Px(CardCanvas.SmallButtonDips);
            int buttonTop = y + (headerHeight - buttonHeight) / 2 + fonts.Px(1);
            if (section.Cells.Count > 0)
            {
                string startText = "Start all";
                int startWidth = c.SmallButtonWidth(startText);
                var start = new Rectangle(right - startWidth, buttonTop, startWidth, buttonHeight);
                c.Button(startText, start, group == null ? null : () => card!.StartAll(group), running == section.Cells.Count ? Theme.Ink3 : Theme.Ink, small: true);
                right = start.Left - fonts.Px(6);

                if (running > 0)
                {
                    // As wide for the question as for the words it takes the
                    // place of, so that no other button slides under the cursor.
                    const string closeText = "Close all", sureText = "Sure?";
                    int closeWidth = Math.Max(c.SmallButtonWidth(closeText), c.SmallButtonWidth(sureText));
                    var close = new Rectangle(right - closeWidth, buttonTop, closeWidth, buttonHeight);
                    c.Button(closing == index ? sureText : closeText, close, group == null ? null : () => card!.CloseAll(group), closing == index ? Theme.Warm : Theme.Ink2, small: true);
                    right = close.Left - fonts.Px(6);
                }

                if (addAbove)
                {
                    var add = new Rectangle(right - fonts.Px(26), buttonTop, fonts.Px(26), buttonHeight);
                    c.Button("", add, group == null ? null : () => card!.AddMenu(group), small: true);
                    using (var pen = new Pen(Theme.Ink2, Math.Max(1f, MathF.Round(1.5f * scale))))
                    {
                        float arm = fonts.Px(10) / 2f;
                        float cx = add.X + add.Width / 2f;
                        float cy = add.Y + add.Height / 2f;
                        c.G.DrawLine(pen, cx - arm, cy, cx + arm, cy);
                        c.G.DrawLine(pen, cx, cy - arm, cx, cy + arm);
                    }

                    right = add.Left - fonts.Px(6);
                }
            }

            int nameLeft = left + fonts.Px(4);
            string shown = CardFonts.Fit(name, fonts.Strong, right - nameLeft - fonts.Px(4));
            c.TextRow(shown, fonts.Strong, nameLeft, y + fonts.Px(1), headerHeight, Theme.Ink);
            int after = nameLeft + CardFonts.Width(shown, fonts.Strong) + fonts.Px(8);
            string note = running > 0 ? $"{running} of {section.Cells.Count} running" : section.Hotkey?.Trim() ?? "";
            if (note.Length > 0 && after + CardFonts.Width(note, fonts.Small) < right)
                c.TextBeside(note, fonts.Small, fonts.Strong, after, y + fonts.Px(1), headerHeight, Theme.Ink3);

            if (group != null)
                c.Hit(new Rectangle(header.X, header.Y, Math.Max(1, right - header.X), header.Height), menu: at => card!.GroupMenu(group, at));

            int top = y + headerHeight;
            int count = section.Cells.Count + (addAbove ? 0 : 1);
            for (int i = 0; i < count; i++)
            {
                var box = new Rectangle(left + i % columns * cellWidth, top + i / columns * cellHeight, cellWidth, cellHeight);
                if (i < section.Cells.Count)
                {
                    var item = group != null && i < group.Items.Count ? group.Items[i] : null;
                    DrawCell(c, fonts, section.Cells[i], box, icon,
                        item == null ? null : () => card!.Open(item),
                        item == null ? null : at => card!.ItemMenu(group!, item, at));
                }
                else
                {
                    // The last place in every group adds to it.
                    int plus = fonts.Px(12);
                    var mark = new RectangleF(box.X + (box.Width - icon) / 2f, box.Y + fonts.Px(8), icon, icon);
                    c.Outline(mark, Theme.TileEdge, fonts.Px(7), Math.Max(1f, scale));
                    using (var pen = new Pen(Theme.Ink3, Math.Max(1f, MathF.Round(1.5f * scale))))
                    {
                        float cx = mark.X + mark.Width / 2f;
                        float cy = mark.Y + mark.Height / 2f;
                        c.G.DrawLine(pen, cx - plus / 2f, cy, cx + plus / 2f, cy);
                        c.G.DrawLine(pen, cx, cy - plus / 2f, cx, cy + plus / 2f);
                    }

                    c.TextCentred("Add", fonts.Small, box.X, box.Width, box.Y + fonts.Px(8) + icon + fonts.Px(7), Theme.Ink3);
                    if (group != null)
                        c.Hit(Inset(box, fonts), click: () => card!.AddMenu(group));
                }
            }

            y = c.EndTile(top + (count + columns - 1) / columns * cellHeight + fonts.Px(4));
        }

        if (claude != null && claude.Cells.Count > 0)
        {
            c.BeginTile(y);
            c.TextRow("Claude", fonts.Strong, left + fonts.Px(4), y + fonts.Px(1), headerHeight, Theme.Ink);

            int top = y + headerHeight;
            for (int i = 0; i < claude.Cells.Count; i++)
            {
                var cell = claude.Cells[i];
                var box = new Rectangle(left + i % columns * cellWidth, top + i / columns * cellHeight, cellWidth, cellHeight);
                DrawCell(c, fonts, cell, box, icon, card == null ? null : () => card.OpenLink(cell.Name, cell.Target), null);
            }

            int bottom = top + (claude.Cells.Count + columns - 1) / columns * cellHeight;

            // Under the icons, the Code sessions last worked in, newest first.
            if (claude.Rows is { Count: > 0 } recent)
            {
                c.Rule(left + fonts.Px(4), bottom + fonts.Px(2), inner - fonts.Px(8));
                bottom += fonts.Px(6);
                int rowHeight = fonts.Px(28);
                foreach (var row in recent)
                {
                    var box = new Rectangle(left, bottom, inner, rowHeight);
                    int noteWidth = row.Note.Length > 0 ? CardFonts.Width(row.Note, fonts.Small) + fonts.Px(10) : 0;
                    c.TextRow(CardFonts.Fit(row.Name, fonts.Body, box.Width - noteWidth - fonts.Px(8)), fonts.Body, box.X + fonts.Px(4), box.Y, box.Height, Theme.Ink);
                    if (row.Note.Length > 0)
                        c.TextRowRight(row.Note, fonts.Small, box.Right - fonts.Px(4), box.Y, box.Height, Theme.Ink3);
                    if (card != null)
                        c.Hit(box, () => card.OpenLink(row.Name, row.Target));
                    bottom += rowHeight;
                }
            }

            y = c.EndTile(bottom + fonts.Px(4));
        }

        // On the ground below the tiles, like every card's buttons.
        int gap = fonts.Px(8);
        int buttons = fonts.Px(CardCanvas.ButtonDips);
        int half = (width - 2 * c.Edge - gap) / 2;
        var newGroup = new Rectangle(c.Edge, y, half, buttons);
        var edit = new Rectangle(newGroup.Right + gap, y, width - c.Edge - newGroup.Right - gap, buttons);
        c.Button("New group", newGroup, card == null ? null : card.NewGroupMenu);
        c.Button("Launcher settings…", edit, card == null ? null : () =>
        {
            card.Dismiss?.Invoke();
            card._host.OpenSettings();
        });
        y += newGroup.Height;

        return c.Finish(y + c.Edge);
    }

    private const int CellDips = 68;

    // Whether a group's last row is full, so that adding to it moves up beside its name.
    private static bool AddsAbove(int items, int columns) => items > 0 && items % columns == 0;

    // About how tall the card comes out with that many icons across; a little over, never under.
    private static int HeightOf(IReadOnlyList<LauncherSection> sections, LauncherSection? claude, int columns, CardFonts fonts)
    {
        int height = fonts.Px(90);
        foreach (var section in sections)
            height += fonts.Px(34 + 14) + (section.Cells.Count + (AddsAbove(section.Cells.Count, columns) ? 0 : 1) + columns - 1) / columns * fonts.Px(CellDips);
        if (sections.Count == 0)
            height += fonts.Px(110);
        if (claude != null)
            height += fonts.Px(34 + 24) + (claude.Cells.Count + columns - 1) / columns * fonts.Px(CellDips) + (claude.Rows?.Count ?? 0) * fonts.Px(28);
        return height;
    }

    private static Rectangle Inset(Rectangle box, CardFonts fonts) =>
        Rectangle.Inflate(box, -fonts.Px(2), -fonts.Px(2));

    private static void DrawCell(CardCanvas c, CardFonts fonts, LauncherCell cell, Rectangle box, int icon, Action? click, Action<Point>? menu)
    {
        var place = new Rectangle(box.X + (box.Width - icon) / 2, box.Y + fonts.Px(8), icon, icon);
        if (cell.Icon != null)
        {
            c.G.DrawImage(cell.Icon, place);
        }
        else
        {
            // Until its icon has been read, and for something that has none:
            // a block with the name's first letter.
            c.Fill(place, Theme.Lifted, fonts.Px(7));
            string letter = cell.Name.Trim().Length > 0 ? cell.Name.Trim()[..1].ToUpperInvariant() : "?";
            var back = c.Back;
            c.Back = Theme.Lifted;
            c.TextIn(letter, fonts.Strong, place, Theme.Ink2);
            c.Back = back;
        }

        int labelTop = place.Bottom + fonts.Px(7);
        string label = CardFonts.Fit(cell.Name, fonts.Small, box.Width - fonts.Px(4));
        c.TextCentred(label, fonts.Small, box.X, box.Width, labelTop, cell.Running ? Theme.Ink : Theme.Ink2);

        // Running: a short bar under the icon, the way the taskbar marks it.
        if (cell.Running)
        {
            int bar = fonts.Px(12);
            c.Fill(new RectangleF(box.X + (box.Width - bar) / 2f, place.Bottom + fonts.Px(3f), bar, Math.Max(2, fonts.Px(2.5f))), Theme.Calm, fonts.Px(1.5f));
        }

        if (click != null || menu != null)
            c.Hit(Inset(box, fonts), click, menu: menu);
    }

    private LauncherGroupConfig? GroupAt(int index)
    {
        var groups = _host.Config().Groups;
        return index >= 0 && index < groups.Count ? groups[index] : null;
    }

    // ---- What is read while the card is open ------------------------------

    // One reading at a time, on a pool thread: which apps are running, the
    // icons that haven't been read yet, and Claude's recent folders once.
    private void Read()
    {
        if (_iconSize == 0 || Interlocked.CompareExchange(ref _reading, 1, 0) != 0)
            return;

        var config = _host.Config();
        var items = config.Groups.SelectMany(group => group.Items).ToList();
        bool wantClaude = config.ShowClaude;
        int size = _iconSize;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            bool changed = false;
            try
            {
                var snapshot = RunningApps.Snapshot();
                var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in items)
                {
                    // Worked out once for as long as the card is open: it
                    // reads a shortcut or asks the shell, every time.
                    if (!_identities.TryGetValue(item.Target, out var identity))
                        _identities[item.Target] = identity = Launcher.Identify(item);
                    if (snapshot.IsRunning(identity))
                        running.Add(item.Target);
                }

                List<ClaudeLink>? claude = null;
                List<ClaudeLink> recent = [];
                bool readClaude;
                lock (_gate)
                    readClaude = wantClaude && _claude == null;
                if (readClaude)
                {
                    // Only where the Claude app is there to answer the links.
                    using var probe = ShellApps.IconForUrl(ClaudeLinks.NewChat, 16);
                    claude = new List<ClaudeLink>();
                    if (probe != null)
                    {
                        claude.AddRange(ClaudeLinks.Fixed);

                        // The sessions themselves where the app's records can be
                        // read, and otherwise the folders they were in.
                        recent = ClaudeLinks.RecentSessions(MostClaudeRows);
                        if (recent.Count == 0)
                            recent = ClaudeLinks.RecentFolders(MostClaudeRows);
                    }
                }

                lock (_gate)
                {
                    if (_closed)
                        return;

                    if (!running.SetEquals(_running))
                    {
                        _running = running;
                        changed = true;
                    }

                    if (claude != null)
                    {
                        _claude = claude;
                        _claudeRecent = recent;
                        changed = true;
                    }
                }

                // Icons one by one, so the first ones show while the rest are read.
                // Files on other PCs last: one that is off takes seconds to
                // say so, and the rest shouldn't wait behind it.
                var targets = items.Select(item => Launcher.Resolve(item.Target)).OrderBy(Launcher.OnNetwork).ToList();
                List<ClaudeLink>? links;
                lock (_gate)
                    links = _claude;
                if (links != null)
                    targets.AddRange(links.Select(link => link.Target));

                int sinceDrawn = 0;
                foreach (string target in targets)
                {
                    lock (_gate)
                    {
                        if (_closed)
                            return;
                        if (_icons.ContainsKey(target))
                            continue;
                    }

                    var icon = ShellApps.IsUrl(target) ? ShellApps.IconForUrl(target, size) : ShellApps.Icon(target, size);
                    lock (_gate)
                    {
                        if (_closed)
                        {
                            icon?.Dispose();
                            return;
                        }

                        _icons[target] = icon;
                    }

                    changed = true;
                    if (++sinceDrawn >= 4)
                    {
                        sinceDrawn = 0;
                        Redraw?.Invoke();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Reading the launcher's apps", ex);
            }
            finally
            {
                Volatile.Write(ref _reading, 0);
                if (changed)
                    Redraw?.Invoke();
            }
        });
    }

    // ---- What a click does -------------------------------------------------

    private void Open(LauncherItemConfig item, bool another = false)
    {
        if (another)
            Launcher.StartLater(item, _host.Problem);
        else
            Launcher.OpenLater(item, _host.Problem);
        Dismiss?.Invoke();
    }

    private void OpenLink(string name, string target)
    {
        Launcher.StartLater(new LauncherItemConfig { Name = name, Target = target }, _host.Problem);
        Dismiss?.Invoke();
    }

    private void StartAll(LauncherGroupConfig group)
    {
        Launcher.StartGroup(group, _host.Problem);
        Dismiss?.Invoke();
    }

    // The first press asks, the second one closes.
    private void CloseAll(LauncherGroupConfig group)
    {
        if (!ReferenceEquals(_closing, group))
        {
            _closing = group;
            _closingAt = Environment.TickCount64;
            return;
        }

        // A double-click is one press, not an answer.
        if (Environment.TickCount64 - _closingAt < SystemInformation.DoubleClickTime)
            return;

        _closing = null;
        Launcher.CloseGroup(group);
        Read();
    }

    // A change to a group, or to something in it. The settings can have been
    // replaced while the menu or window that asked for it was open; a change
    // to what is no longer in them would be lost without a word.
    private void Change(LauncherGroupConfig group, Action<LauncherConfig> change)
    {
        if (_host.Config().Groups.Any(there => ReferenceEquals(there, group)))
        {
            Change(change);
            return;
        }

        _host.Problem("The launcher was changed elsewhere meanwhile; try that again");
        Redraw?.Invoke();
    }

    private void Change(Action<LauncherConfig> change)
    {
        _closing = null;
        _host.Edit(change);
        Read();
        Redraw?.Invoke();
    }

    // ---- Menus -------------------------------------------------------------

    // What an item does waits until its menu has closed, and runs from the
    // message loop: some of it opens a window, and a menu must not be let
    // go of while one of its items is still at work. The card stays open
    // through both.
    private ToolStripMenuItem Item(string text, Action click, bool enabled = true)
    {
        var item = new ToolStripMenuItem(text) { Enabled = enabled };
        var context = SynchronizationContext.Current;
        item.Click += (_, _) =>
        {
            _host.Hold(true);
            if (context != null)
                context.Post(_ => Work(), null);
            else
                Work();
        };

        void Work()
        {
            try
            {
                click();
            }
            catch (Exception ex)
            {
                Log.Error("A launcher menu's action", ex);
            }
            finally
            {
                _host.Hold(false);
            }
        }

        return item;
    }

    private void ItemMenu(LauncherGroupConfig group, LauncherItemConfig item, Point at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(Item("Open", () => Open(item)));

        // Open goes to the window of an app that has one.
        bool running;
        lock (_gate)
            running = _running.Contains(item.Target);
        if (running)
            menu.Items.Add(Item("Start another", () => Open(item, another: true)));

        string target = Launcher.Resolve(item.Target);
        // A file on another PC is not asked after here: one that is off would hold the menu up for seconds.
        string? file = ShellApps.IsUrl(target) ? null
            : Launcher.OnNetwork(target) ? target
            : ShellApps.Identify(target).ExePath ?? (File.Exists(target) || Directory.Exists(target) ? target : null);
        if (file != null)
        {
            menu.Items.Add(Item("Show where it is", () =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true })?.Dispose();
                }
                catch (Exception ex)
                {
                    Log.Error("Showing where a launcher item is", ex);
                }

                Dismiss?.Invoke();
            }));
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Change…", () =>
        {
            if (LauncherDialogs.EditItem(item) is { } edited)
            {
                Change(group, _ =>
                {
                    item.Name = edited.Name;
                    item.Target = edited.Target;
                    item.Args = edited.Args;
                });
            }
        }));

        int index = group.Items.IndexOf(item);
        menu.Items.Add(Item("Move left", () => Change(group, _ => Move(group.Items, index, -1)), index > 0));
        menu.Items.Add(Item("Move right", () => Change(group, _ => Move(group.Items, index, 1)), index >= 0 && index < group.Items.Count - 1));

        var others = _host.Config().Groups.Where(other => !ReferenceEquals(other, group)).ToList();
        if (others.Count > 0)
        {
            var move = new ToolStripMenuItem("Move to");
            foreach (var other in others)
            {
                move.DropDownItems.Add(Item(other.Name.Length > 0 ? Launcher.MenuText(other.Name) : "Group", () => Change(group, _ =>
                {
                    group.Items.Remove(item);
                    other.Items.Add(item);
                })));
            }

            menu.Items.Add(move);
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Remove", () => Change(group, _ => group.Items.Remove(item))));
        _host.ShowMenu(menu, at);
    }

    private void GroupMenu(LauncherGroupConfig group, Point at)
    {
        var groups = _host.Config().Groups;
        int index = groups.IndexOf(group);
        var menu = new ContextMenuStrip();
        menu.Items.Add(Item("Start all", () => StartAll(group), group.Items.Count > 0));
        menu.Items.Add(Item("Close all", () =>
        {
            // The same question as the button asks, on that button. With
            // nothing running there is no button, and nothing to close; an
            // app that has only just started brings it at the next reading.
            _closing = null;
            CloseAll(group);
            Read();
            Redraw?.Invoke();
        }, group.Items.Count > 0));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Rename…", () =>
        {
            if (LauncherDialogs.Ask("Rename group", "Name", group.Name) is { Length: > 0 } name)
                Change(group, _ => group.Name = name);
        }));
        menu.Items.Add(Item("Hotkey and more…", () =>
        {
            Dismiss?.Invoke();
            _host.OpenSettings();
        }));
        menu.Items.Add(Item("Move up", () => Change(group, _ => Move(groups, index, -1)), index > 0));
        menu.Items.Add(Item("Move down", () => Change(group, _ => Move(groups, index, 1)), index >= 0 && index < groups.Count - 1));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item(group.Items.Count > 1 ? $"Delete the group and its {group.Items.Count} items" : group.Items.Count == 1 ? "Delete the group and its item" : "Delete the group", () => Change(group, _ => groups.Remove(group))));
        _host.ShowMenu(menu, at);
    }

    private void AddMenu(LauncherGroupConfig group)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(Item("An app…", () =>
        {
            if (LauncherDialogs.PickApp() is { } app)
                Add(group, app.Name, app.Target);
        }));

        // What is on the taskbar now, pinned or running, that the group lacks.
        var taskbar = new ToolStripMenuItem("From the taskbar");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var button in _host.TaskbarApps())
        {
            if (button.DisplayName.Length == 0 || !seen.Add(button.AppId))
                continue;

            taskbar.DropDownItems.Add(Item(Launcher.MenuText(button.DisplayName), () =>
            {
                if (Launcher.TargetOf(button) is { } target)
                    Add(group, button.DisplayName, target);
                else
                    _host.Problem($"Couldn't tell how {button.DisplayName} is started");
            }));
        }

        taskbar.Enabled = taskbar.DropDownItems.Count > 0;
        menu.Items.Add(taskbar);
        menu.Items.Add(Item("A file or program…", () =>
        {
            if (LauncherDialogs.PickFile() is { } file)
                Add(group, "", file);
        }));
        menu.Items.Add(Item("A folder…", () =>
        {
            if (LauncherDialogs.PickFolder() is { } folder)
                Add(group, "", folder);
        }));
        menu.Items.Add(Item("A link…", () =>
        {
            if (LauncherDialogs.EditItem(new LauncherItemConfig(), "Add a link", "A web address, or a link an app answers to: steam://…, claude://… A claude.ai address opens in the Claude app.") is { } link)
                Add(group, link.Name, link.Target, link.Args);
        }));

        Native.GetCursorPos(out var cursor);
        _host.ShowMenu(menu, new Point(cursor.X, cursor.Y));
    }

    private void NewGroupMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(Item("An empty group…", () =>
        {
            if (LauncherDialogs.Ask("New group", "Name", "") is { Length: > 0 } name)
                Change(config => config.Groups.Add(new LauncherGroupConfig { Name = name }));
        }));
        menu.Items.Add(Item("A group of what's on the taskbar", () =>
        {
            var group = new LauncherGroupConfig { Name = "Taskbar" };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var button in _host.TaskbarApps())
            {
                if (button.DisplayName.Length > 0 && seen.Add(button.AppId) && Launcher.TargetOf(button) is { } target)
                    group.Items.Add(new LauncherItemConfig { Name = button.DisplayName, Target = target });
            }

            if (group.Items.Count == 0)
                _host.Problem("Couldn't read the taskbar's apps");
            else
                Change(config => config.Groups.Add(group));
        }));

        Native.GetCursorPos(out var cursor);
        _host.ShowMenu(menu, new Point(cursor.X, cursor.Y));
    }

    private void Add(LauncherGroupConfig group, string name, string target, string? args = null)
    {
        // The name is settled now, so that drawing the card never has to ask the shell for it.
        var item = new LauncherItemConfig { Name = name, Target = target, Args = string.IsNullOrWhiteSpace(args) ? null : args };
        item.Name = Launcher.NameOf(item);
        Change(group, _ => group.Items.Add(item));
    }

    private static void Move<T>(List<T> list, int index, int by)
    {
        int to = index + by;
        if (index < 0 || index >= list.Count || to < 0 || to >= list.Count)
            return;

        (list[index], list[to]) = (list[to], list[index]);
    }
}
