using System.Globalization;

namespace TaskbarKit;

/// <summary>
/// The card under the panel's clock: the time with seconds, the date in full,
/// and a month calendar with week numbers. The wheel over the calendar, or the
/// arrows, move it a month at a time.
/// </summary>
internal sealed class ClockCard : Card
{
    private int _monthOffset;
    private string _drawnAt = "";

    // Checked four times a second so the seconds turn over on time; the card
    // is only drawn again when the second has changed.
    public override int RefreshMs => 250;

    public override void Opened() => _monthOffset = 0;

    public override bool Tick() => Stamp(DateTime.Now) != _drawnAt;

    public override CardImage Render(float scale)
    {
        var now = DateTime.Now;
        _drawnAt = Stamp(now);
        return Draw(now, _monthOffset, scale, offset => _monthOffset = Math.Clamp(offset, -1200, 1200));
    }

    private static string Stamp(DateTime now) => now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <param name="monthOffset">How many months the calendar is turned from the present one.</param>
    /// <param name="turn">Called with a new offset when the calendar is turned. Null for a picture that answers nothing.</param>
    public static CardImage Draw(DateTime now, int monthOffset, float scale, Action<int>? turn)
    {
        var culture = CultureInfo.CurrentCulture;
        var format = culture.DateTimeFormat;
        using var fonts = new CardFonts(scale);

        int pad = fonts.Px(20);
        int cell = fonts.Px(30);
        int weekColumn = fonts.Px(26);
        int row = fonts.Px(26);
        int width = pad * 2 + weekColumn + cell * 7;

        using var c = new CardCanvas(width, fonts.Px(440), fonts);
        int y = c.Edge;
        c.BeginTile(y);

        // The time, whose line has room of its own above the digits. The AM or PM sits where the widest time would end, so it
        // stays put as the digits change.
        bool twelveHour = Theme.TwelveHour(culture);
        string time = now.ToString(twelveHour ? "h:mm:ss" : "H:mm:ss", culture);
        c.Text(time, fonts.Clock, pad - fonts.Px(2), y, Theme.Ink);
        if (twelveHour)
        {
            string widest = string.Concat(time.Select(ch => char.IsDigit(ch) ? '0' : ch));
            int after = pad + Math.Max(CardFonts.Width(time, fonts.Clock), CardFonts.Width(widest, fonts.Clock)) + fonts.Px(5);
            c.TextBeside(now.ToString("tt", culture), fonts.Strong, fonts.Clock, after, y, fonts.LineHeight(fonts.Clock), Theme.Ink2);
        }

        y += fonts.LineHeight(fonts.Clock) + fonts.Px(1);

        c.Text(CardFonts.Fit(now.ToString("D", culture), fonts.Body, width - 2 * pad), fonts.Body, pad, y, Theme.Ink2);
        y += fonts.LineHeight(fonts.Body) + fonts.Px(3);

        int daysInYear = DateTime.IsLeapYear(now.Year) ? 366 : 365;
        string facts = $"Week {WeekOf(now, culture)}  ·  Day {now.DayOfYear} of {daysInYear}";
        string utc = "UTC " + now.ToUniversalTime().ToString(twelveHour ? "h:mm tt" : "H:mm", culture);
        int room = width - 2 * pad - CardFonts.Width(utc, fonts.Small) - fonts.Px(8);
        if (CardFonts.Width(facts, fonts.Small) > room)
            facts = facts[..facts.LastIndexOf(" of ", StringComparison.Ordinal)];
        c.Text(CardFonts.Fit(facts, fonts.Small, room), fonts.Small, pad, y, Theme.Ink3);
        c.TextRight(utc, fonts.Small, width - pad, y, Theme.Ink3);
        y = c.EndTile(y + fonts.LineHeight(fonts.Small) + fonts.Px(10));

        c.BeginTile(y);
        y += fonts.Px(6);

        // The month, with arrows to turn it and a way back once it is turned.
        var month = new DateTime(now.Year, now.Month, 1).AddMonths(monthOffset);
        int calendarTop = y;
        c.TextRow(month.ToString("MMMM yyyy", culture), fonts.Strong, pad, y, row, Theme.Ink);

        // The arrows stand over the last two days of the week.
        int gridLeft = pad + weekColumn;
        int button = fonts.Px(24);
        var next = new Rectangle(gridLeft + 6 * cell + (cell - button) / 2, y + (row - button) / 2, button, button);
        var previous = new Rectangle(next.Left - cell, next.Top, button, button);
        int glyph = fonts.Px(11);
        c.Glyph(Glyphs.ChevronLeft, Centred(previous, glyph), Theme.Ink2);
        c.Glyph(Glyphs.ChevronRight, Centred(next, glyph), Theme.Ink2);

        Rectangle today = Rectangle.Empty;
        if (monthOffset != 0)
        {
            int todayWidth = c.SmallButtonWidth("Today");
            int todayTall = fonts.Px(CardCanvas.SmallButtonDips);
            today = new Rectangle(previous.Left - todayWidth - fonts.Px(4), y + (row - todayTall) / 2, todayWidth, todayTall);
            c.Button("Today", today, null, small: true);
        }

        y += row + fonts.Px(2);

        // Day names, starting on the day the week starts on here.
        int first = (int)format.FirstDayOfWeek;
        for (int i = 0; i < 7; i++)
        {
            string name = format.ShortestDayNames[(first + i) % 7];
            c.TextCentred(name, fonts.Small, gridLeft + i * cell, cell, y, Theme.Ink3);
        }

        y += fonts.LineHeight(fonts.Small) + fonts.Px(4);

        // Six weeks always, so the card keeps its size from month to month.
        var day = month.AddDays(-((7 + (int)month.DayOfWeek - first) % 7));
        int dot = fonts.Px(24);
        for (int week = 0; week < 6; week++)
        {
            c.TextRow(WeekOf(day, culture).ToString(culture), fonts.Small, pad, y, row, Theme.Ink3);
            for (int i = 0; i < 7; i++)
            {
                var box = new Rectangle(gridLeft + i * cell, y, cell, row);
                string number = day.Day.ToString(culture);
                if (day.Date == now.Date)
                {
                    c.Fill(new RectangleF(box.Left + (cell - dot) / 2f, box.Top + (row - dot) / 2f, dot, dot), Theme.Fill, dot / 2f);
                    c.Back = Theme.Fill;
                    c.TextIn(number, fonts.Strong, box, Theme.Ground);
                    c.Back = Theme.Tile;
                }
                else
                {
                    bool weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                    Color ink = day.Month != month.Month ? Theme.Dim : weekend ? Theme.Ink2 : Theme.Ink;
                    c.TextIn(number, fonts.Body, box, ink);
                }

                day = day.AddDays(1);
            }

            y += row;
        }

        if (turn != null)
        {
            // Wheel away from you for earlier months, towards you for later ones.
            c.Hit(new Rectangle(0, calendarTop, width, y - calendarTop), wheel: notches => turn(monthOffset - notches));
            c.Hit(previous, () => turn(monthOffset - 1));
            c.Hit(next, () => turn(monthOffset + 1));
            if (!today.IsEmpty)
                c.Hit(today, () => turn(0));
        }

        y = c.EndTile(y + fonts.Px(6));
        return c.Finish(y);
    }

    private static int WeekOf(DateTime date, CultureInfo culture)
    {
        // Where weeks start on Monday and the first has four days, that is ISO
        // 8601, which .NET's own count gets wrong at the end of some Decembers.
        var format = culture.DateTimeFormat;
        if (format.CalendarWeekRule == CalendarWeekRule.FirstFourDayWeek && format.FirstDayOfWeek == DayOfWeek.Monday)
            return ISOWeek.GetWeekOfYear(date);

        // The days here are counted in this calendar whatever the language's own is.
        return CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(date, format.CalendarWeekRule, format.FirstDayOfWeek);
    }

    private static RectangleF Centred(Rectangle box, int size) =>
        new(box.Left + (box.Width - size) / 2f, box.Top + (box.Height - size) / 2f, size, size);
}

/// <summary>
/// The card under the red microphone, which only shows while the microphone
/// is muted: what that means, the key that undoes it, and a button that does.
/// </summary>
internal sealed class MicCard(Func<string?> hotkey, Action unmute) : Card
{
    // Unmuting takes the red microphone off the panel, and the card with it.
    public override CardImage Render(float scale) => Draw(hotkey(), scale, () =>
    {
        unmute();
        Dismiss?.Invoke();
    });

    public static CardImage Draw(string? hotkey, float scale, Action? unmute)
    {
        using var fonts = new CardFonts(scale);
        int pad = fonts.Px(20);
        int disc = fonts.Px(34);
        int icon = fonts.Px(18);
        int left = pad + disc + fonts.Px(12);
        const string press = "Press", undo = "to unmute";
        int gap = fonts.Px(6);

        int pressWidth = hotkey != null ? CardFonts.Width(press, fonts.Body) : 0;
        int noteWidth = hotkey != null
            ? pressWidth + gap + fonts.KeyWidth(hotkey) + gap + CardFonts.Width(undo, fonts.Body)
            : CardFonts.Width("Apps can't hear you", fonts.Body);
        int width = left + Math.Max(fonts.Px(170), noteWidth) + pad;

        using var c = new CardCanvas(width, fonts.Px(125), fonts);
        int y = c.Edge;
        c.BeginTile(y);
        y += fonts.Px(12);

        int titleHeight = fonts.LineHeight(fonts.Title);
        int noteTall = fonts.Px(24);
        int text = titleHeight + fonts.Px(3) + noteTall;
        var middle = new PointF(pad + disc / 2f, y + text / 2f);
        c.Fill(new RectangleF(pad, middle.Y - disc / 2f, disc, disc), Theme.Blend(Theme.Tile, Theme.Alert, 0.18), disc / 2f);
        c.Glyph(Glyphs.MicrophoneOff, new RectangleF(middle.X - icon / 2f, middle.Y - icon / 2f, icon, icon), Theme.Alert);

        c.Text("Microphone muted", fonts.Title, left, y, Theme.Ink);
        y += titleHeight + fonts.Px(3);

        if (hotkey != null)
        {
            c.TextRow(press, fonts.Body, left, y, noteTall, Theme.Ink2);
            int x = left + pressWidth + gap;
            x += c.Key(hotkey, x, y, noteTall) + gap;
            c.TextRow(undo, fonts.Body, x, y, noteTall, Theme.Ink2);
        }
        else
        {
            c.TextRow("Apps can't hear you", fonts.Body, left, y, noteTall, Theme.Ink2);
        }

        y = c.EndTile(y + noteTall + fonts.Px(12));

        var button = new Rectangle(c.Edge, y, width - 2 * c.Edge, fonts.Px(CardCanvas.ButtonDips));
        c.Button("Unmute", button, unmute);
        y += button.Height;

        return c.Finish(y + c.Edge);
    }
}
