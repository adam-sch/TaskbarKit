using System.Drawing.Drawing2D;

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
            swap.Add(new("anywhere", combo));
        if (config.Panel.Enabled && config.Panel.ShowVolume && Switcher.Configured(config).Count >= 2)
            swap.Add(new("panel, device icon", [Mouse("Click")]));
        swap.Add(new("tray icon", [Mouse("Left-click")]));

        var volume = new List<SheetRow>();
        if (config.Wheel.Enabled)
            volume.Add(new("taskbar", [Mouse("Scroll")]));
        if (anywhere != null)
            volume.Add(new("anywhere", [.. anywhere, Plus, Mouse("Scroll")]));

        var mute = new List<SheetRow>();
        if (config.MiddleClickMute)
            mute.Add(new("empty taskbar", [Mouse("Middle-click")]));
        if (anywhere != null)
            mute.Add(new("anywhere", [.. anywhere, Plus, Mouse("Middle-click")]));
        mute.Add(new("tray icon", [Mouse("Middle-click")]));

        var mic = new List<SheetRow>();
        foreach (var combo in Combos(config.MicMuteHotkeys, ref usesEither))
            mic.Add(new("anywhere", combo));

        var media = new List<SheetRow>();
        if (config.Panel.Enabled && config.Panel.ShowMedia)
        {
            media.Add(new("panel, playing", [Mouse("Scroll"), Then, new("skip", TokenKind.Text)]));
            media.Add(new("panel, playing", [Mouse("Middle-click"), Then, new("play / pause", TokenKind.Text)]));
        }

        var apps = new List<SheetRow>();
        if (config.Wheel.Enabled && config.AppVolume)
            apps.Add(new("app's button", [Mouse("Scroll"), Then, new("its volume", TokenKind.Text)]));
        if (config.MiddleClickClose)
            apps.Add(new("app's button", [Mouse("Middle-click"), Then, new("close", TokenKind.Text)]));

        var mixer = new List<SheetRow>();
        foreach (var combo in Combos(config.MixerHotkeys, ref usesEither))
            mixer.Add(new("anywhere", combo));
        foreach (var modifiers in ModifierChoices(Hotkey.ParseModifierRule(config.MixerClickModifiers), ref usesEither))
            mixer.Add(new("taskbar", [.. modifiers, Plus, Mouse("Middle-click")]));
        mixer.Add(new("tray icon", [Mouse("Right-click"), Then, new("Volume mixer", TokenKind.Text)]));

        var launcher = new List<SheetRow>();
        if (config.Launcher.Enabled)
        {
            if (config.Panel.Enabled && config.Panel.ShowLauncher && config.Panel.ShowCards)
            {
                launcher.Add(new("panel, launcher", [Mouse("Click"), Then, new("groups to start", TokenKind.Text)]));
                launcher.Add(new("on the launcher", [Mouse("Right-click"), Then, new("change", TokenKind.Text)]));
            }

            foreach (var group in config.Launcher.Groups)
            {
                if (string.IsNullOrWhiteSpace(group.Hotkey))
                    continue;

                foreach (var combo in Combos([group.Hotkey], ref usesEither))
                    launcher.Add(new(group.Name.Length > 0 ? $"start {group.Name}" : "start a group", combo));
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
            notes.Add("Ctrl / Shift: either one, left or right");
        if (config.Wheel.Enabled || anywhere != null)
            notes.Add($"Volume: {VolumeStep(config)}% per notch");
        if (string.Equals((config.Mixer ?? "classic").Trim(), "classic", StringComparison.OrdinalIgnoreCase))
            notes.Add("Mixer: the same action closes it");
        if (config.Panel.Enabled && config.Panel.ShowCards)
            notes.Add("Rest on a panel item, or click it, for its card");
        notes.Add("Shown while Alt is held over empty taskbar");

        return new SheetContent(sections.ToArray(), notes.ToArray());
    }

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

/// <summary>Draws a <see cref="SheetContent"/> as a dark card, two columns of sections over a line of notes.</summary>
internal static class CheatSheetRenderer
{
    private static readonly Color Background = Theme.Surface;
    private static readonly Color Ink = Theme.Ink;
    private static readonly Color Ink2 = Theme.Ink2;
    private static readonly Color Ink3 = Theme.Ink3;
    private static readonly Color Line = Theme.Line;
    private static readonly Color KeyFill = Theme.Raised;
    private static readonly Color KeyEdge = Theme.Edge;

    private const TextFormatFlags Flags =
        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    private sealed class Fonts : IDisposable
    {
        public readonly Font Title;
        public readonly Font Heading;
        public readonly Font Where;
        public readonly Font Key;
        public readonly Font Mouse;
        public readonly Font Note;

        public Fonts(float s)
        {
            string face = Glyphs.TextFontName;
            Title = new Font(face, 15f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            Heading = new Font(face, 13.5f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            Where = new Font(face, 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            Key = new Font(face, 13f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            Mouse = new Font(face, 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            Note = new Font(face, 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        public void Dispose()
        {
            Title.Dispose();
            Heading.Dispose();
            Where.Dispose();
            Key.Dispose();
            Mouse.Dispose();
            Note.Dispose();
        }
    }

    /// <param name="scale">Device pixels per DIP: 1.25 at 120 DPI.</param>
    public static Bitmap Render(SheetContent content, float scale)
    {
        float s = scale;
        using var fonts = new Fonts(s);

        int pad = Px(18, s);
        int columnGap = Px(30, s);
        int sectionGap = Px(14, s);
        int headingGap = Px(6, s);
        int whereGap = Px(12, s);
        int tokenGap = Px(5, s);
        int chipHeight = TextHeight(fonts.Key) + Px(8, s);
        int rowHeight = chipHeight + Px(7, s);
        int headingHeight = TextHeight(fonts.Heading);
        const string title = "TaskbarKit controls";
        int titleHeight = TextHeight(fonts.Title);

        // Sections split into two columns, the first half on the left.
        var sections = content.Sections;
        int leftCount = (sections.Length + 1) / 2;
        var columns = new[] { sections[..leftCount], sections[leftCount..] }.Where(c => c.Length > 0).ToArray();

        var whereWidths = columns.Select(c => c.SelectMany(x => x.Rows).Select(r => Measure(r.Where, fonts.Where)).DefaultIfEmpty(0).Max()).ToArray();
        var columnWidths = new int[columns.Length];
        var columnHeights = new int[columns.Length];
        for (int c = 0; c < columns.Length; c++)
        {
            int width = 0;
            int height = 0;
            foreach (var section in columns[c])
            {
                width = Math.Max(width, Measure(section.Title, fonts.Heading));
                foreach (var row in section.Rows)
                    width = Math.Max(width, whereWidths[c] + whereGap + TokensWidth(row.How, fonts, s, tokenGap));
                height += (height > 0 ? sectionGap : 0) + headingHeight + headingGap + section.Rows.Length * rowHeight;
            }

            columnWidths[c] = width;
            columnHeights[c] = height;
        }

        int bodyWidth = columnWidths.Sum() + columnGap * Math.Max(0, columns.Length - 1);
        bodyWidth = Math.Max(bodyWidth, Measure(title, fonts.Title));
        int bodyHeight = columnHeights.DefaultIfEmpty(0).Max();

        var noteLines = WrapNotes(content.Notes, fonts.Note, bodyWidth);
        int noteLineHeight = TextHeight(fonts.Note) + Px(4, s);
        int notesTop = pad + titleHeight + Px(14, s) + bodyHeight + Px(14, s);

        int width2 = pad * 2 + bodyWidth;
        int height2 = notesTop + Px(12, s) + noteLines.Count * noteLineHeight + pad - Px(4, s);

        // 24-bit: GDI text drawn on a 32-bit bitmap leaves its alpha at zero.
        var bitmap = new Bitmap(width2, height2, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        DrawText(g, title, fonts.Title, pad, pad, Ink);
        int top = pad + titleHeight + Px(14, s);

        int x = pad;
        for (int c = 0; c < columns.Length; c++)
        {
            int y = top;
            foreach (var section in columns[c])
            {
                DrawText(g, section.Title, fonts.Heading, x, y, Ink);
                y += headingHeight + headingGap;

                foreach (var row in section.Rows)
                {
                    using (var line = new Pen(Line, Math.Max(1, Px(1, s))))
                        g.DrawLine(line, x, y, x + columnWidths[c], y);

                    int middle = y + rowHeight / 2;
                    DrawText(g, row.Where, fonts.Where, x, middle - TextHeight(fonts.Where) / 2, Ink2);
                    DrawTokens(g, row.How, fonts, s, x + whereWidths[c] + whereGap, middle - chipHeight / 2, chipHeight, tokenGap);
                    y += rowHeight;
                }

                y += sectionGap;
            }

            x += columnWidths[c] + columnGap;
        }

        using (var line = new Pen(Line, Math.Max(1, Px(1, s))))
            g.DrawLine(line, pad, notesTop, pad + bodyWidth, notesTop);

        int noteY = notesTop + Px(12, s);
        foreach (string text in noteLines)
        {
            DrawText(g, text, fonts.Note, pad, noteY, Ink3);
            noteY += noteLineHeight;
        }

        return bitmap;
    }

    private static int TokensWidth(Token[] tokens, Fonts fonts, float s, int gap)
    {
        int width = 0;
        foreach (var token in tokens)
            width += (width > 0 ? gap : 0) + TokenWidth(token, fonts, s);
        return width;
    }

    private static int TokenWidth(Token token, Fonts fonts, float s) => token.Kind switch
    {
        TokenKind.Key => Measure(token.Text, fonts.Key) + Px(16, s),
        TokenKind.Mouse => Measure(token.Text, fonts.Mouse) + Px(20, s),
        TokenKind.Separator => Measure(token.Text, fonts.Mouse),
        _ => Measure(token.Text, fonts.Key),
    };

    private static void DrawTokens(Graphics g, Token[] tokens, Fonts fonts, float s, int x, int y, int height, int gap)
    {
        foreach (var token in tokens)
        {
            int width = TokenWidth(token, fonts, s);
            var box = new Rectangle(x, y, width, height);
            const TextFormatFlags centred = Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;

            switch (token.Kind)
            {
                case TokenKind.Key:
                {
                    // A key has depth: a darker edge that is thicker underneath.
                    float radius = Px(5, s);
                    int edge = Math.Max(1, Px(1, s));
                    using (var edgeBrush = new SolidBrush(KeyEdge))
                        FillRounded(g, edgeBrush, box, radius);
                    using (var fill = new SolidBrush(KeyFill))
                        FillRounded(g, fill, new RectangleF(box.X + edge, box.Y + edge, box.Width - 2 * edge, box.Height - edge - Px(3, s)), radius - edge);
                    TextRenderer.DrawText(g, token.Text, fonts.Key, new Rectangle(box.X, box.Y, box.Width, box.Height - Px(2, s)), Ink, KeyFill, centred);
                    break;
                }

                case TokenKind.Mouse:
                {
                    // A mouse action is a flat pill.
                    using var pen = new Pen(KeyEdge, Math.Max(1, Px(1.25f, s)));
                    using var path = Rounded(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), (box.Height - 1) / 2f);
                    g.DrawPath(pen, path);
                    TextRenderer.DrawText(g, token.Text, fonts.Mouse, box, Ink, Background, centred);
                    break;
                }

                case TokenKind.Separator:
                    TextRenderer.DrawText(g, token.Text, fonts.Mouse, box, Ink3, Background, centred);
                    break;

                default:
                    TextRenderer.DrawText(g, token.Text, fonts.Key, box, Ink, Background, centred);
                    break;
            }

            x += width + gap;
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
            if (current.Length > 0 && Measure(attempt, font) > width)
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

    private static void DrawText(Graphics g, string text, Font font, int x, int y, Color color) =>
        TextRenderer.DrawText(g, text, font, new Point(x, y), color, Background, Flags);

    private static int Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, Flags).Width;

    private static int TextHeight(Font font) => TextRenderer.MeasureText("Ag", font, Size.Empty, Flags).Height;

    private static void FillRounded(Graphics g, Brush brush, RectangleF box, float radius)
    {
        using var path = Rounded(box, radius);
        g.FillPath(brush, path);
    }

    private static GraphicsPath Rounded(RectangleF box, float radius)
    {
        float d = Math.Max(0.5f, Math.Min(radius * 2, Math.Min(box.Width, box.Height)));
        var path = new GraphicsPath();
        path.AddArc(box.X, box.Y, d, d, 180, 90);
        path.AddArc(box.Right - d, box.Y, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
        path.AddArc(box.X, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static int Px(float dips, float scale) => (int)MathF.Round(dips * scale);
}
