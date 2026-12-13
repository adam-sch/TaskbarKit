using System.Diagnostics;

namespace TaskbarKit;

/// <summary>What the settings window needs from the running app.</summary>
internal sealed class SettingsHost
{
    public required Func<IReadOnlyList<AudioDevice>> ActiveOutputs { get; init; }

    /// <summary>Writes the settings to config.json and applies them.</summary>
    public required Action<AppConfig> Save { get; init; }

    public required Func<bool> GetAutostart { get; init; }
    public required Action<bool> SetAutostart { get; init; }

    /// <summary>Lets go of the global hotkeys while one is being recorded, so pressing it reaches the window.</summary>
    public required Action SuspendHotkeys { get; init; }
    public required Action ResumeHotkeys { get; init; }
}

/// <summary>
/// Every setting in one window, so nobody has to edit config.json. It works on
/// a copy of the settings and changes nothing until Save. On a first run it
/// opens by itself with a short welcome.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly AppConfig _config;
    private readonly SettingsHost _host;
    private readonly List<Action> _apply = new();
    private readonly List<DeviceRef> _devices = new();
    private readonly HashSet<DeviceRef> _ticked = new();
    private readonly IReadOnlyList<AudioDevice> _active;
    private CheckedListBox? _deviceList;
    private bool _autostart;

    /// <summary>The pages, for --dump-settings.</summary>
    public TabControl Tabs { get; }

    public SettingsForm(AppConfig current, SettingsHost host, bool firstRun)
    {
        _config = ConfigStore.Clone(current);
        _host = host;
        _active = host.ActiveOutputs();
        _autostart = host.GetAutostart();

        Text = "TaskbarKit settings";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font(Glyphs.TextFontName, 9.5f);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = true;
        ClientSize = new Size(620, 660);
        MinimumSize = new Size(560, 480);
        // A grey that reads on a dark title bar and on a light one.
        using (var icon = Glyphs.RenderIcon(Glyphs.Speakers, 32, Color.FromArgb(0x9c, 0x9c, 0x9c)))
            Icon = (Icon)icon.Clone();

        var tabs = Tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 5) };
        tabs.TabPages.Add(Page("Audio", AudioPage));
        tabs.TabPages.Add(Page("Hotkeys", HotkeysPage));
        tabs.TabPages.Add(Page("Mouse", MousePage));
        tabs.TabPages.Add(Page("Panel and weather", PanelPage));
        tabs.TabPages.Add(Page("Monitors", MonitorsPage));
        tabs.TabPages.Add(Page("General", GeneralPage));

        var save = new Button { Text = "Save", AutoSize = true, MinimumSize = new Size(88, 30) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(88, 30), DialogResult = DialogResult.Cancel };
        save.Click += (_, _) => SaveAndClose();
        AcceptButton = save;
        CancelButton = cancel;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(10, 8, 10, 10),
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);

        Controls.Add(tabs);
        if (firstRun)
        {
            Controls.Add(new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = 88,
                Padding = new Padding(14, 10, 14, 6),
                Text = "Welcome to TaskbarKit. Tick the devices to swap between below, and set your weather location "
                    + "under Panel and weather. Everything else can stay as it is. Hold Alt over empty taskbar space "
                    + "any time to see all the controls.",
            });
        }
        Controls.Add(buttons);
    }

    private void SaveAndClose()
    {
        foreach (var apply in _apply)
            apply();

        _config.SwapDevices = _devices.Where(_ticked.Contains).ToList();
        _host.Save(_config);
        if (_autostart != _host.GetAutostart())
            _host.SetAutostart(_autostart);

        DialogResult = DialogResult.OK;
        Close();
    }

    // ---- Pages --------------------------------------------------------------

    private void AudioPage(TableLayoutPanel page)
    {
        Heading(page, "Swap between");
        Note(page, "The swap goes through the ticked devices in this order. Two or more.");

        foreach (var reference in Switcher.Configured(_config))
        {
            _devices.Add(reference);
            _ticked.Add(reference);
        }
        foreach (var device in _active)
        {
            if (!_devices.Any(r => Switcher.Resolve(r, _active)?.Id == device.Id))
                _devices.Add(new DeviceRef { Id = device.Id, Name = device.Name });
        }

        _deviceList = new CheckedListBox { CheckOnClick = true, Height = 190, Dock = DockStyle.Fill, IntegralHeight = false };
        _deviceList.ItemCheck += (_, e) =>
        {
            var reference = _devices[e.Index];
            if (e.NewValue == CheckState.Checked)
                _ticked.Add(reference);
            else
                _ticked.Remove(reference);
        };
        FillDevices(0);

        var up = new Button { Text = "Move up", AutoSize = true };
        var down = new Button { Text = "Move down", AutoSize = true };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        var order = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(6, 0, 0, 0) };
        order.Controls.Add(up);
        order.Controls.Add(down);

        var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(_deviceList, 0, 0);
        row.Controls.Add(order, 1, 0);
        Full(page, row);

        Check(page, "Also switch the device for calls", _config.SwitchCommunicationsDevice, on => _config.SwitchCommunicationsDevice = on);
        Check(page, "Show a popup when the output changes", _config.ShowSwapPopup, on => _config.ShowSwapPopup = on);

        void Move(int by)
        {
            int from = _deviceList!.SelectedIndex;
            int to = from + by;
            if (from < 0 || to < 0 || to >= _devices.Count)
                return;
            (_devices[from], _devices[to]) = (_devices[to], _devices[from]);
            FillDevices(to);
        }
    }

    private void FillDevices(int select)
    {
        var list = _deviceList!;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var reference in _devices)
        {
            var resolved = Switcher.Resolve(reference, _active);
            string name = resolved?.Name ?? $"{reference.Name} (not connected)";
            list.Items.Add(name, _ticked.Contains(reference));
        }
        if (select >= 0 && select < list.Items.Count)
            list.SelectedIndex = select;
        list.EndUpdate();
    }

    private void HotkeysPage(TableLayoutPanel page)
    {
        Note(page, "Click in a box and press the keys. Global hotkeys are paused while you do.");
        HotkeyList(page, "Swap output", _config.SwapHotkeys);
        HotkeyList(page, "Mute microphone", _config.MicMuteHotkeys);
        HotkeyList(page, "Open the volume mixer", _config.MixerHotkeys);

        Heading(page, "Volume mixer");
        Choice(page, "Opens", _config.Mixer,
            [("classic", "The classic per-app mixer"), ("flyout", "The sound output flyout"), ("settings", "Sound settings")],
            value => _config.Mixer = value);
        Choice(page, "Middle-click on taskbar with", _config.MixerClickModifiers,
            [("Ctrl|Shift", "Ctrl or Shift"), ("Ctrl", "Ctrl"), ("Shift", "Shift"), ("Ctrl+Shift", "Ctrl and Shift together"), ("none", "Off")],
            value => _config.MixerClickModifiers = value);
    }

    private void MousePage(TableLayoutPanel page)
    {
        Heading(page, "Scrolling");
        Check(page, "Scroll over the taskbar to change the volume", _config.Wheel.Enabled, on => _config.Wheel.Enabled = on);
        Check(page, "Over an app's button, change that app's volume when it plays sound", _config.AppVolume, on => _config.AppVolume = on);
        Number(page, "Volume step per notch (%)", _config.Wheel.StepPercent, 1, 25, 1, value => _config.Wheel.StepPercent = (int)value);
        Choice(page, "Volume popup", _config.Wheel.Mode,
            [("native", "Windows' own"), ("api", "TaskbarKit's")],
            value => _config.Wheel.Mode = value);

        Heading(page, "Middle-click");
        Check(page, "On empty taskbar space: mute", _config.MiddleClickMute, on => _config.MiddleClickMute = on);
        Check(page, "On a running app's button: close it", _config.MiddleClickClose, on => _config.MiddleClickClose = on);

        Heading(page, "Anywhere");
        Note(page, "While this key is held, scrolling changes the volume and a middle click mutes, anywhere on screen. It is ignored while a full-screen app, such as a game, is in front.");
        Choice(page, "Key", _config.AnywhereKey,
            [("none", "Off"), ("LCtrl", "Left Ctrl"), ("RCtrl", "Right Ctrl"), ("LShift", "Left Shift"), ("RShift", "Right Shift"),
             ("LAlt", "Left Alt"), ("RAlt", "Right Alt"), ("CapsLock", "Caps Lock")],
            value => _config.AnywhereKey = value);
    }

    private void PanelPage(TableLayoutPanel page)
    {
        Heading(page, "Panel");
        Check(page, "Show the clock and weather on the taskbar", _config.Panel.Enabled, on => _config.Panel.Enabled = on);
        Check(page, "Show what's playing", _config.Panel.ShowMedia, on => _config.Panel.ShowMedia = on);
        Check(page, "Show the output device and volume", _config.Panel.ShowVolume, on => _config.Panel.ShowVolume = on);
        Check(page, "Show processor and memory use", _config.Panel.ShowMeters, on => _config.Panel.ShowMeters = on);
        Check(page, "Show network speed beside them", _config.Panel.ShowNetwork, on => _config.Panel.ShowNetwork = on);
        Check(page, "Show the launcher's button", _config.Panel.ShowLauncher, on => _config.Panel.ShowLauncher = on);
        Check(page, "Open a card when the cursor rests on a part of the panel", _config.Panel.ShowCards, on => _config.Panel.ShowCards = on);
        Number(page, "Size", (decimal)Math.Clamp(_config.Panel.Scale, 0.5, 3.0), 0.5m, 3.0m, 0.1m, value => _config.Panel.Scale = (double)value, decimals: 1);

        Heading(page, "At the left end of the taskbar");
        Note(page, "These parts sit at the main taskbar's left end while it is empty, as it is with the icons in the middle. Otherwise they stay with the rest, beside the tray.");
        var left = PanelPartNames.Parse(_config.Panel.LeftParts);
        Checks(page, PanelPartNames.Movable.Select(part => (part.Text, (left & part.Part) != 0, (Action<bool>)(on =>
        {
            _config.Panel.LeftParts.RemoveAll(name => string.Equals(name?.Trim(), part.Name, StringComparison.OrdinalIgnoreCase));
            if (on)
                _config.Panel.LeftParts.Add(part.Name);
        }))).ToArray());

        Heading(page, "Weather");
        Note(page, "A city (\"Chicago, IL\"), a postal code, or coordinates (\"41.88, -87.63\"). Empty for no weather.");
        var location = new TextBox { Text = _config.Weather.Location, Dock = DockStyle.Fill };
        var check = new Button { Text = "Check", AutoSize = true };
        var found = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 6, 3, 3) };
        check.Click += async (_, _) =>
        {
            string text = location.Text.Trim();
            if (text.Length == 0)
            {
                found.Text = "No location: the panel shows the clock only.";
                return;
            }

            found.Text = "Looking it up…";
            check.Enabled = false;
            try
            {
                var place = await WeatherService.FindPlaceAsync(text, CancellationToken.None);
                found.Text = place != null ? $"Found {place.Name} ({place.Latitude:0.##}, {place.Longitude:0.##})" : "Couldn't find that place.";
            }
            catch (Exception ex)
            {
                found.Text = $"Couldn't look it up: {ex.Message}";
            }
            finally
            {
                check.Enabled = true;
            }
        };
        _apply.Add(() => _config.Weather.Location = location.Text.Trim());

        var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(location, 0, 0);
        row.Controls.Add(check, 1, 0);
        Full(page, row);
        Full(page, found);

        Choice(page, "Units", _config.Weather.Units,
            [("fahrenheit", "Fahrenheit"), ("celsius", "Celsius")],
            value => _config.Weather.Units = value);
    }

    private void MonitorsPage(TableLayoutPanel page)
    {
        var bars = _config.SideBars;
        Heading(page, "Other monitors");
        Note(page, "Where Windows shows a taskbar on another monitor, the panel can go on it too, in the empty space "
            + "beside its buttons. It leaves parts out, and then hides, as the buttons take up the room.");
        Check(page, "Show the panel on the taskbars of other monitors", _config.Panel.OtherTaskbars, on => _config.Panel.OtherTaskbars = on);
        Note(page, "On a monitor with no taskbar, TaskbarKit can put a bar of its own: a strip like the taskbar, on the same edge. "
            + "Windows keeps other windows clear of it. Right-click a bar for this app's menu.");
        Check(page, "Show a bar on monitors that have no taskbar", bars.Enabled, on => bars.Enabled = on);

        MonitorInfo[] monitors;
        try
        {
            monitors = Monitors.List();
        }
        catch (Exception ex)
        {
            Log.Error("Listing the monitors", ex);
            monitors = [];
        }

        if (monitors.Length < 2)
            Note(page, "This PC has one monitor at the moment.");

        foreach (var monitor in monitors)
        {
            if (monitor.Main)
                continue;

            string title = char.ToUpperInvariant(monitor.Name[0]) + monitor.Name[1..];
            Heading(page, $"{title} monitor ({monitor.Bounds.Width} × {monitor.Bounds.Height})");
            if (monitor.HasTaskbar)
                Note(page, "Windows shows a taskbar here, so the panel goes on that.");

            // Settings typed in by hand are kept; a monitor with none gets an entry on Save.
            var entry = bars.Monitors.FirstOrDefault(m => string.Equals(m.Monitor?.Trim(), monitor.Name, StringComparison.OrdinalIgnoreCase));
            bool known = entry != null;
            entry ??= new MonitorBarConfig { Monitor = monitor.Name };
            _apply.Add(() =>
            {
                if (!known)
                    bars.Monitors.Add(entry);
            });

            Check(page, monitor.HasTaskbar ? "Show the panel on this monitor" : "Show a bar on this monitor", entry.Enabled, on => entry.Enabled = on);
            Checks(page,
                ("Clock", entry.ShowClock, on => entry.ShowClock = on),
                ("Weather", entry.ShowWeather, on => entry.ShowWeather = on),
                ("Volume", entry.ShowVolume, on => entry.ShowVolume = on),
                ("Playing", entry.ShowMedia, on => entry.ShowMedia = on),
                ("Meters", entry.ShowMeters, on => entry.ShowMeters = on),
                ("Launcher", entry.ShowLauncher, on => entry.ShowLauncher = on));
            Choice(page, "Where the parts sit", entry.Align,
                monitor.HasTaskbar
                    ? [("auto", "Wherever is free"), ("left", "At the left end"), ("center", "In the widest gap"), ("right", "Beside the clock")]
                    : [("auto", "At the right"), ("left", "At the left"), ("center", "In the middle"), ("right", "At the right (always)")],
                value => entry.Align = value);
        }
    }

    private void GeneralPage(TableLayoutPanel page)
    {
        Check(page, "Start with Windows", _autostart, on => _autostart = on);
        Check(page, "Keep this PC awake", _config.KeepAwake, on => _config.KeepAwake = on);
        Check(page, "Hold Alt over empty taskbar space for the cheat sheet", _config.CheatSheet, on => _config.CheatSheet = on);
        Check(page, "Install updates automatically", _config.AutoUpdate, on => _config.AutoUpdate = on);

        var file = new LinkLabel
        {
            Text = "Open config.json",
            AutoSize = true,
            Margin = new Padding(3, 14, 3, 3),
            LinkColor = SystemColors.ControlText,
            ActiveLinkColor = SystemColors.ControlText,
        };
        file.LinkClicked += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(ConfigStore.FilePath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Error("Opening config.json", ex);
            }
        };
        Full(page, file);
        Note(page, $"TaskbarKit {Updater.CurrentVersionText}");
    }

    // ---- Building blocks ------------------------------------------------------

    private static TabPage Page(string title, Action<TableLayoutPanel> build)
    {
        // One column: every row is a whole control or a label-and-control strip,
        // so a long checkbox can never squeeze another row's dropdown.
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            AutoScroll = true,
            Padding = new Padding(12, 10, 12, 10),
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        build(table);

        // An empty last row takes up the slack, so the rows above keep their natural height.
        table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        page.Controls.Add(table);
        return page;
    }

    private static void Full(TableLayoutPanel page, Control control)
    {
        page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.Controls.Add(control, 0, page.RowCount++);
    }

    private static void Row(TableLayoutPanel page, string label, Control control)
    {
        var strip = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        strip.Controls.Add(new Label { Text = label, AutoSize = true, MinimumSize = new Size(230, 0), Margin = new Padding(3, 6, 12, 3) });
        strip.Controls.Add(control);
        Full(page, strip);
    }

    private static void Heading(TableLayoutPanel page, string text)
    {
        var label = new Label { Text = text, AutoSize = true, Margin = new Padding(3, page.RowCount == 0 ? 4 : 16, 3, 4) };
        label.Font = new Font(label.Font, FontStyle.Bold);
        Full(page, label);
    }

    private static void Note(TableLayoutPanel page, string text) =>
        Full(page, new Label { Text = text, AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 2, 3, 6) });

    private void Check(TableLayoutPanel page, string text, bool value, Action<bool> set)
    {
        var box = new CheckBox { Text = text, Checked = value, AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
        _apply.Add(() => set(box.Checked));
        Full(page, box);
    }

    /// <summary>Several tick boxes side by side on one row.</summary>
    private void Checks(TableLayoutPanel page, params (string Text, bool Value, Action<bool> Set)[] boxes)
    {
        var strip = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 2, 0, 2) };
        foreach (var (text, value, set) in boxes)
        {
            var box = new CheckBox { Text = text, Checked = value, AutoSize = true, Margin = new Padding(3, 4, 14, 2) };
            _apply.Add(() => set(box.Checked));
            strip.Controls.Add(box);
        }

        Full(page, strip);
    }

    private void Number(TableLayoutPanel page, string label, decimal value, decimal min, decimal max, decimal step, Action<decimal> set, int decimals = 0)
    {
        var box = new NumericUpDown { Minimum = min, Maximum = max, Increment = step, DecimalPlaces = decimals, Width = 80 };
        box.Value = Math.Clamp(value, min, max);
        _apply.Add(() => set(box.Value));
        Row(page, label, box);
    }

    private void Choice(TableLayoutPanel page, string label, string? current, (string Value, string Text)[] options, Action<string> set)
    {
        var list = options.ToList();
        if (current != null && !list.Any(o => string.Equals(o.Value, current, StringComparison.OrdinalIgnoreCase)))
            list.Add((current, current)); // Something typed into config.json by hand is kept.

        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        foreach (var option in list)
            box.Items.Add(option.Text);
        int index = list.FindIndex(o => string.Equals(o.Value, current, StringComparison.OrdinalIgnoreCase));
        box.SelectedIndex = Math.Max(0, index);
        _apply.Add(() => set(list[box.SelectedIndex].Value));
        Row(page, label, box);
    }

    private void HotkeyList(TableLayoutPanel page, string title, List<string> hotkeys)
    {
        Heading(page, title);

        var list = new ListBox { Height = 72, Dock = DockStyle.Fill, IntegralHeight = false };
        foreach (string hotkey in hotkeys)
            list.Items.Add(hotkey);

        var recorder = new HotkeyBox { Width = 200 };
        recorder.Enter += (_, _) => _host.SuspendHotkeys();
        recorder.Leave += (_, _) => _host.ResumeHotkeys();
        var add = new Button { Text = "Add", AutoSize = true };
        var remove = new Button { Text = "Remove", AutoSize = true };
        add.Click += (_, _) =>
        {
            if (recorder.Spec is { } spec && !list.Items.Contains(spec))
                list.Items.Add(spec);
            recorder.Clear();
        };
        remove.Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0)
                list.Items.RemoveAt(list.SelectedIndex);
        };

        var controls = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        controls.Controls.Add(recorder);
        controls.Controls.Add(add);
        controls.Controls.Add(remove);

        Full(page, list);
        Full(page, controls);
        _apply.Add(() =>
        {
            hotkeys.Clear();
            hotkeys.AddRange(list.Items.Cast<string>());
        });
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Leaving a recorder by closing the window doesn't always raise Leave.
        _host.ResumeHotkeys();
        base.OnFormClosed(e);
    }
}

/// <summary>A box that shows the key combination pressed in it, such as "Ctrl+Shift+F13".</summary>
internal sealed class HotkeyBox : TextBox
{
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;

    public HotkeyBox()
    {
        ReadOnly = true;
        PlaceholderText = "Press keys…";
        ShortcutsEnabled = false;
    }

    /// <summary>The combination last pressed, in the form config.json uses, or null.</summary>
    public string? Spec { get; private set; }

    public new void Clear()
    {
        Spec = null;
        Text = "";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (msg.Msg is not (WM_KEYDOWN or WM_SYSKEYDOWN))
            return base.ProcessCmdKey(ref msg, keyData);

        Keys key = keyData & Keys.KeyCode;
        Keys modifiers = keyData & Keys.Modifiers;

        // Plain Tab still moves on, so the window can be used from the keyboard.
        if (key == Keys.Tab && modifiers == Keys.None)
            return base.ProcessCmdKey(ref msg, keyData);

        var parts = new List<string>();
        if (Native.GetAsyncKeyState(Keyboard.VK_LWIN) < 0 || Native.GetAsyncKeyState(Keyboard.VK_RWIN) < 0)
            parts.Add("Win");
        if ((modifiers & Keys.Control) != 0)
            parts.Add("Ctrl");
        if ((modifiers & Keys.Alt) != 0)
            parts.Add("Alt");
        if ((modifiers & Keys.Shift) != 0)
            parts.Add("Shift");

        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin or Keys.None)
        {
            // Only modifiers so far: show them and wait for the key.
            Text = parts.Count > 0 ? string.Join("+", parts) + "+…" : "";
            Spec = null;
            return true;
        }

        parts.Add(KeyName(key));
        string spec = string.Join("+", parts);
        if (Hotkey.TryParse(spec, out _, out _, out _))
        {
            Spec = spec;
            Text = spec;
        }
        else
        {
            Spec = null;
            Text = $"{spec} can't be used";
        }

        return true;
    }

    private static string KeyName(Keys key) => key switch
    {
        Keys.Back => "Backspace",
        Keys.Return => "Enter",
        Keys.Escape => "Esc",
        Keys.Prior => "PageUp",
        Keys.Next => "PageDown",
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
        _ => key.ToString(),
    };
}
