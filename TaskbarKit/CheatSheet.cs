namespace TaskbarKit;

internal enum TokenKind
{
    Key,
    Mouse,
    Separator,
    Text,
}

internal readonly record struct Token(string Text, TokenKind Kind);

internal sealed record SheetRow(string Where, Token[] How);

internal sealed record SheetSection(string Title, SheetRow[] Rows);

internal sealed record SheetContent(SheetSection[] Sections, string[] Notes);

/// <summary>
/// Describes every control TaskbarKit currently offers, built from the live
/// settings so it always matches what the keys and buttons actually do.
/// </summary>
internal static class CheatSheet
{
    private static readonly Token Plus = new("+", TokenKind.Separator);
    private static readonly Token Or = new("/", TokenKind.Separator);
    private static readonly Token Then = new("→", TokenKind.Separator);

    public static SheetContent Build(AppConfig config)
    {
        bool usesEither = false;
        List<Token>? anywhere = HoldKeyTokens(config.AnywhereKey);

        var swap = new List<SheetRow>();
        foreach (var combo in Combos(config.SwapHotkeys, ref usesEither))
            swap.Add(new("Anywhere", combo));
        if (config.Panel.Enabled && config.Panel.ShowVolume && Switcher.Configured(config).Count >= 2)
            swap.Add(new("Device icon", [Mouse("Click")]));
        swap.Add(new("Tray icon", [Mouse("Left-click")]));

        var volume = new List<SheetRow>();
        if (config.Wheel.Enabled)
            volume.Add(new("Taskbar", [Mouse("Scroll")]));
        if (anywhere != null)
            volume.Add(new("Anywhere", [.. anywhere, Plus, Mouse("Scroll")]));

        var mute = new List<SheetRow>();
        if (config.MiddleClickMute)
            mute.Add(new("Empty taskbar", [Mouse("Middle-click")]));
        if (anywhere != null)
            mute.Add(new("Anywhere", [.. anywhere, Plus, Mouse("Middle-click")]));
        mute.Add(new("Tray icon", [Mouse("Middle-click")]));

        var mic = new List<SheetRow>();
        foreach (var combo in Combos(config.MicMuteHotkeys, ref usesEither))
            mic.Add(new("Anywhere", combo));

        var media = new List<SheetRow>();
        if (config.Panel.Enabled && config.Panel.ShowMedia)
        {
            media.Add(new("What's playing", [Mouse("Scroll"), Then, new("skip", TokenKind.Text)]));
            media.Add(new("What's playing", [Mouse("Middle-click"), Then, new("play or pause", TokenKind.Text)]));
        }

        var apps = new List<SheetRow>();
        if (config.Wheel.Enabled && config.AppVolume)
            apps.Add(new("An app's button", [Mouse("Scroll"), Then, new("its volume", TokenKind.Text)]));
        if (config.MiddleClickClose)
            apps.Add(new("An app's button", [Mouse("Middle-click"), Then, new("close it", TokenKind.Text)]));

        var mixer = new List<SheetRow>();
        foreach (var combo in Combos(config.MixerHotkeys, ref usesEither))
            mixer.Add(new("Anywhere", combo));
        foreach (var modifiers in ModifierChoices(Hotkey.ParseModifierRule(config.MixerClickModifiers), ref usesEither))
            mixer.Add(new("Taskbar", [.. modifiers, Plus, Mouse("Middle-click")]));
        mixer.Add(new("Tray icon", [Mouse("Right-click"), Then, new("Volume mixer", TokenKind.Text)]));

        var launcher = new List<SheetRow>();
        if (config.Launcher.Enabled)
        {
            if (config.Panel.Enabled && config.Panel.ShowLauncher && config.Panel.ShowCards)
            {
                launcher.Add(new("Launcher's button", [Mouse("Click"), Then, new("open the groups", TokenKind.Text)]));
                launcher.Add(new("On its card", [Mouse("Right-click"), Then, new("edit", TokenKind.Text)]));
            }

            foreach (var group in config.Launcher.Groups)
            {
                if (string.IsNullOrWhiteSpace(group.Hotkey))
                    continue;

                foreach (var combo in Combos([group.Hotkey], ref usesEither))
                    launcher.Add(new(group.Name.Length > 0 ? $"Start {Brief(group.Name)}" : "Start a group", combo));
            }
        }

        var sections = new List<SheetSection>
        {
            new("Swap output", swap.ToArray()),
            new("Volume", volume.ToArray()),
            new("Mute", mute.ToArray()),
            new("Microphone mute", mic.ToArray()),
            new("Volume mixer", mixer.ToArray()),
            new("Media", media.ToArray()),
            new("Apps", apps.ToArray()),
            new("Launcher", launcher.ToArray()),
        };
        sections.RemoveAll(section => section.Rows.Length == 0);

        var notes = new List<string>();
        if (usesEither)
            notes.Add("Ctrl / Shift: either one");
        if (config.Wheel.Enabled || anywhere != null)
            notes.Add($"Volume: {VolumeStep(config)}% per notch");
        if (string.Equals((config.Mixer ?? "classic").Trim(), "classic", StringComparison.OrdinalIgnoreCase))
            notes.Add("Do the same again to close the mixer");
        if (config.Panel.Enabled && config.Panel.ShowCards)
            notes.Add("Rest on a part of the panel, or click it, for its card");
        notes.Add("Shown while Alt is held over empty taskbar");

        return new SheetContent(sections.ToArray(), notes.ToArray());
    }

    // A long name would make the whole sheet wide.
    private static string Brief(string name) => name.Length > 24 ? name[..23].TrimEnd() + "…" : name;

    private static Token Key(string text) => new(text, TokenKind.Key);

    private static Token Mouse(string text) => new(text, TokenKind.Mouse);

    private static int VolumeStep(AppConfig config)
    {
        int step = Math.Clamp(config.Wheel.StepPercent, 1, 25);

        // Native mode sends volume-key presses, which move the level by 2.
        return string.Equals(config.Wheel.Mode, "api", StringComparison.OrdinalIgnoreCase) ? step : Math.Max(1, step / 2) * 2;
    }

    /// <summary>
    /// Turns hotkey settings into display rows. Hotkeys that share a key and
    /// differ only in which single modifier is held collapse into one row, so
    /// "Ctrl+F13, Shift+F13, Ctrl+Shift+F13" reads "Ctrl / Shift + F13".
    /// </summary>
    private static List<Token[]> Combos(IEnumerable<string> specs, ref bool usesEither)
    {
        var groups = new List<(string Key, List<string[]> ModifierSets)>();
        foreach (string raw in specs)
        {
            string spec = raw?.Trim() ?? "";
            if (spec.Length == 0 || !Hotkey.TryParse(spec, out _, out _, out _))
                continue;

            var modifiers = new List<(int Order, string Label)>();
            string key = "";
            foreach (string part in spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var modifier = ModifierLabel(part);
                if (modifier != null)
                    modifiers.Add(modifier.Value);
                else if (!part.Equals("fn", StringComparison.OrdinalIgnoreCase))
                    key = KeyLabel(part);
            }

            string[] set = modifiers.OrderBy(m => m.Order).Select(m => m.Label).Distinct().ToArray();
            int index = groups.FindIndex(g => g.Key == key);
            if (index < 0)
                groups.Add((key, [set]));
            else
                groups[index].ModifierSets.Add(set);
        }

        var rows = new List<Token[]>();
        foreach (var (key, sets) in groups)
        {
            foreach (var modifiers in Collapse(sets, ref usesEither))
                rows.Add(modifiers.Length == 0 ? [Key(key)] : [.. modifiers, Plus, Key(key)]);
        }

        return rows;
    }

    /// <summary>
    /// Display rows for a "Ctrl|Shift" style rule, one row per distinct
    /// alternative after collapsing single modifiers into "Ctrl / Shift".
    /// </summary>
    private static List<Token[]> ModifierChoices(uint[] alternatives, ref bool usesEither)
    {
        var sets = new List<string[]>();
        foreach (uint mask in alternatives)
        {
            var labels = new List<string>();
            if ((mask & Native.MOD_CONTROL) != 0)
                labels.Add("Ctrl");
            if ((mask & Native.MOD_SHIFT) != 0)
                labels.Add("Shift");
            if ((mask & Native.MOD_ALT) != 0)
                labels.Add("Alt");
            if ((mask & Native.MOD_WIN) != 0)
                labels.Add("Win");
            sets.Add(labels.ToArray());
        }

        return Collapse(sets, ref usesEither);
    }

    /// <summary>
    /// Single modifiers become one "A / B" choice. A combination made only of
    /// those modifiers adds nothing (holding both still works) and is dropped.
    /// Anything else gets its own entry.
    /// </summary>
    private static List<Token[]> Collapse(List<string[]> sets, ref bool usesEither)
    {
        var singles = sets.Where(s => s.Length == 1).Select(s => s[0]).Distinct().ToList();
        var result = new List<Token[]>();

        if (singles.Count > 0)
        {
            var tokens = new List<Token>();
            foreach (string label in singles)
            {
                if (tokens.Count > 0)
                    tokens.Add(Or);
                tokens.Add(Key(label));
            }

            usesEither |= singles.Count > 1;
            result.Add(tokens.ToArray());
        }

        var seen = new HashSet<string>();
        foreach (var set in sets)
        {
            if (set.Length == 1 || (set.Length > 1 && set.All(singles.Contains)))
                continue;
            if (!seen.Add(string.Join("+", set)))
                continue;

            var tokens = new List<Token>();
            foreach (string label in set)
            {
                if (tokens.Count > 0)
                    tokens.Add(Plus);
                tokens.Add(Key(label));
            }

            result.Add(tokens.ToArray());
        }

        return result;
    }

    private static (int Order, string Label)? ModifierLabel(string part)
    {
        return part.Replace(" ", "").ToLowerInvariant() switch
        {
            "ctrl" or "control" => (0, "Ctrl"),
            "lctrl" or "leftctrl" => (0, "Left Ctrl"),
            "rctrl" or "rightctrl" => (0, "Right Ctrl"),
            "shift" => (1, "Shift"),
            "lshift" or "leftshift" => (1, "Left Shift"),
            "rshift" or "rightshift" => (1, "Right Shift"),
            "alt" => (2, "Alt"),
            "lalt" or "leftalt" => (2, "Left Alt"),
            "ralt" or "rightalt" => (2, "Right Alt"),
            "win" or "windows" => (3, "Win"),
            _ => null,
        };
    }

    /// <summary>The keys of a held key or pair, with a plus between them. Null when there is none.</summary>
    private static List<Token>? HoldKeyTokens(string? name)
    {
        if (Hotkey.HoldKeysFromName(name) == 0)
            return null;

        var tokens = new List<Token>();
        foreach (string part in name!.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (tokens.Count > 0)
                tokens.Add(Plus);
            tokens.Add(Key(HoldKeyLabel(part) ?? part));
        }

        return tokens;
    }

    private static string? HoldKeyLabel(string? name)
    {
        if (Hotkey.HoldKeyFromName(name) == 0)
            return null;

        string text = name!.Trim();
        return text.Replace(" ", "").ToLowerInvariant() switch
        {
            "lwin" or "leftwin" => "Left Win",
            "rwin" or "rightwin" => "Right Win",
            _ => ModifierLabel(text)?.Label ?? KeyLabel(text),
        };
    }

    private static string KeyLabel(string part)
    {
        string name = part.Replace(" ", "").ToLowerInvariant();
        switch (name)
        {
            case "backspace":
            case "bksp":
                return "Backspace";
            case "esc":
            case "escape":
                return "Esc";
            case "enter":
            case "return":
                return "Enter";
            case "space":
            case "spacebar":
                return "Space";
            case "pgup":
            case "pageup":
                return "Page Up";
            case "pgdn":
            case "pagedown":
                return "Page Down";
            case "ins":
            case "insert":
                return "Insert";
            case "del":
            case "delete":
                return "Delete";
        }

        if (name.Length == 1)
            return name.ToUpperInvariant();

        if (name.Length > 0 && !char.IsDigit(name[0]) && Enum.TryParse(name, ignoreCase: true, out Keys parsed))
            return (parsed & Keys.KeyCode).ToString();

        return part.Trim();
    }
}

/// <summary>
/// Draws a <see cref="SheetContent"/> like a card: each section on a tile of
/// its own, in two columns, over a line or two of notes.
/// </summary>
internal static class CheatSheetRenderer
{
    private const string Title = "TaskbarKit controls";
    private const float SheetRowDips = 28f;

    /// <param name="scale">Device pixels per DIP: 1.25 at 120 DPI.</param>
    public static Bitmap Render(SheetContent content, float scale)
    {
        using var fonts = new CardFonts(scale);
        int edge = fonts.Px(8);
        int pad = fonts.Px(12);
        int side = fonts.Px(16);
        int row = fonts.Px(SheetRowDips);
        int whereGap = fonts.Px(16);
        int above = fonts.Px(9);
        int below = fonts.Px(5);
        int heading = fonts.LineHeight(fonts.Strong) + fonts.Px(5);

        int Tall(SheetSection section) => above + heading + section.Rows.Length * row + below;

        var columns = Split(content.Sections, section => Tall(section) + edge);
        var whereWidths = columns.Select(column => column.SelectMany(section => section.Rows).Max(r => CardFonts.Width(r.Where, fonts.Body))).ToArray();
        var widths = columns.Select((column, i) => 2 * pad + Math.Max(
            column.Max(section => CardFonts.Width(section.Title, fonts.Strong)),
            whereWidths[i] + whereGap + column.SelectMany(section => section.Rows).Max(r => TokensWidth(r.How, fonts)))).ToArray();
        var heights = columns.Select(column => column.Sum(section => Tall(section) + edge)).ToArray();

        int width = Math.Max(edge + widths.Sum(w => w + edge), 2 * side + CardFonts.Width(Title, fonts.Title));
        int body = heights.DefaultIfEmpty(0).Max();

        var notes = WrapNotes(content.Notes, fonts.Small, width - 2 * side);
        int noteTall = fonts.LineHeight(fonts.Small) + fonts.Px(4);
        int room = fonts.LineHeight(fonts.Title) + fonts.Px(40) + body + notes.Count * noteTall + fonts.Px(24);

        using var c = new CardCanvas(width, room, fonts);
        int top = c.Heading(Title, null);

        int x = edge;
        for (int i = 0; i < columns.Length; i++)
        {
            int y = top;
            for (int s = 0; s < columns[i].Length; s++)
            {
                var section = columns[i][s];

                // The last tile of the shorter column reaches down as far as
                // the longer one, so that the sheet has a straight foot.
                int tall = Tall(section) + (s == columns[i].Length - 1 ? body - heights[i] : 0);
                c.Tile(new Rectangle(x, y, widths[i], tall));
                c.Back = Theme.Tile;

                int line = y + above;
                c.Text(section.Title, fonts.Strong, x + pad, line, Theme.Ink);
                line += heading;
                for (int r = 0; r < section.Rows.Length; r++)
                {
                    if (r > 0)
                        c.Rule(x + pad, line, widths[i] - 2 * pad);
                    c.TextRow(section.Rows[r].Where, fonts.Body, x + pad, line, row, Theme.Ink2);
                    DrawTokens(c, section.Rows[r].How, x + pad + whereWidths[i] + whereGap, line, row);
                    line += row;
                }

                c.Back = Theme.Ground;
                y += tall + edge;
            }

            x += widths[i] + edge;
        }

        int note = top + body + fonts.Px(4);
        foreach (string text in notes)
        {
            c.Text(text, fonts.Small, side, note, Theme.Ink3);
            note += noteTall;
        }

        return c.Finish(note + fonts.Px(8)).Bitmap;
    }

    /// <summary>
    /// Sections in two columns, in their order, broken where the longer of
    /// the two comes out shortest.
    /// </summary>
    internal static SheetSection[][] Split(SheetSection[] sections, Func<SheetSection, int> height)
    {
        int best = sections.Length;
        int shortest = int.MaxValue;
        for (int left = 1; left <= sections.Length; left++)
        {
            int longer = Math.Max(sections[..left].Sum(height), sections[left..].Sum(height));
            if (longer < shortest)
            {
                shortest = longer;
                best = left;
            }
        }

        return new[] { sections[..best], sections[best..] }.Where(column => column.Length > 0).ToArray();
    }

    private static int Gap(CardFonts fonts) => fonts.Px(5);

    private static int TokensWidth(Token[] tokens, CardFonts fonts) =>
        tokens.Sum(token => TokenWidth(token, fonts)) + Math.Max(0, tokens.Length - 1) * Gap(fonts);

    private static int TokenWidth(Token token, CardFonts fonts) => token.Kind switch
    {
        TokenKind.Key => fonts.KeyWidth(token.Text),
        TokenKind.Mouse => CardFonts.Width(token.Text, fonts.Small) + fonts.Px(18),
        TokenKind.Separator => CardFonts.Width(token.Text, fonts.Small),
        _ => CardFonts.Width(token.Text, fonts.Body),
    };

    private static void DrawTokens(CardCanvas c, Token[] tokens, int x, int top, int height)
    {
        var fonts = c.Fonts;
        foreach (var token in tokens)
        {
            int width = TokenWidth(token, fonts);
            switch (token.Kind)
            {
                case TokenKind.Key:
                    c.Key(token.Text, x, top, height);
                    break;

                case TokenKind.Mouse:
                {
                    // A key has depth; what the mouse does is a flat pill.
                    int tall = fonts.LineHeight(fonts.Small) + fonts.Px(6);
                    var pill = new Rectangle(x, top + (height - tall) / 2, width, tall);
                    c.Outline(pill, Theme.Blend(Theme.Tile, Theme.Ink, 0.24), (tall - 1) / 2f, Math.Max(1, fonts.Px(1)));
                    c.TextIn(token.Text, fonts.Small, pill, Theme.Ink);
                    break;
                }

                case TokenKind.Separator:
                    c.TextRow(token.Text, fonts.Small, x, top, height, Theme.Ink3);
                    break;

                default:
                    c.TextRow(token.Text, fonts.Body, x, top, height, Theme.Ink);
                    break;
            }

            x += width + Gap(fonts);
        }
    }

    private static List<string> WrapNotes(string[] notes, Font font, int width)
    {
        const string separator = "   ·   ";
        var lines = new List<string>();
        string current = "";
        foreach (string note in notes)
        {
            string attempt = current.Length == 0 ? note : current + separator + note;
            if (current.Length > 0 && CardFonts.Width(attempt, font) > width)
            {
                lines.Add(current);
                current = note;
            }
            else
            {
                current = attempt;
            }
        }

        if (current.Length > 0)
            lines.Add(current);
        return lines;
    }
}

/// <summary>
/// The cheat sheet as a window of its own, opened from the tray menu, in the
/// middle of the screen the cursor is on. A click, any key or going to
/// another window closes it, as with a menu.
/// </summary>
internal sealed class ControlsForm : Form
{
    private readonly Bitmap _sheet;

    public ControlsForm(SheetContent content, Point at)
    {
        _sheet = CheatSheetRenderer.Render(content, CardPopup.ScaleAt(at));

        Text = "TaskbarKit controls";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Ground;
        DoubleBuffered = true;
        KeyPreview = true;
        TopMost = true;

        var area = Screen.FromPoint(at).WorkingArea;
        Bounds = new Rectangle(area.X + (area.Width - _sheet.Width) / 2, area.Y + Math.Max(0, (area.Height - _sheet.Height) / 2), _sheet.Width, _sheet.Height);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = Native.DWMWCP_ROUND;
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        int edge = Theme.Edge.R | (Theme.Edge.G << 8) | (Theme.Edge.B << 16);
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref edge, sizeof(int));
    }

    // The sheet is drawn for the screen it opens on and stays that size.
    protected override void WndProc(ref Message m)
    {
        if (m.Msg != Native.WM_DPICHANGED)
            base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e) => e.Graphics.DrawImageUnscaled(_sheet, 0, 0);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Close();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (IsHandleCreated && !Disposing)
            BeginInvoke(Close);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _sheet.Dispose();
        base.Dispose(disposing);
    }
}
