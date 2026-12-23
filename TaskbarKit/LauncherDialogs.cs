namespace TaskbarKit;

/// <summary>
/// The small windows the launcher asks things in: a name, an item's details,
/// which app. Each comes to the front on its own, since the app has no main
/// window for it to belong to.
/// </summary>
internal static class LauncherDialogs
{
    /// <summary>Asks for one line of text. Null when cancelled.</summary>
    public static string? Ask(string title, string label, string initial)
    {
        using var form = NewForm(title, 380);
        var layout = NewLayout(form);
        var box = new TextBox { Text = initial, Dock = DockStyle.Fill };
        AddRow(layout, label, box);
        AddButtons(form, layout);
        return Show(form) ? box.Text.Trim() : null;
    }

    /// <summary>An item's name, target and arguments. Null when cancelled or left without a target.</summary>
    public static LauncherItemConfig? EditItem(LauncherItemConfig item, string title = "Change", string? note = null)
    {
        using var form = NewForm(title, 520);
        var layout = NewLayout(form);
        if (note != null)
        {
            var text = new Label { Text = note, AutoSize = true, MaximumSize = new Size(form.LogicalToDeviceUnits(480), 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 3, 3, 8) };
            layout.Controls.Add(text);
            layout.SetColumnSpan(text, 2);
        }

        var name = new TextBox { Text = item.Name, Dock = DockStyle.Fill };
        var target = new TextBox { Text = item.Target, Dock = DockStyle.Fill };
        var args = new TextBox { Text = item.Args ?? "", Dock = DockStyle.Fill };
        AddRow(layout, "Name", name);
        AddRow(layout, "Opens", target);
        AddRow(layout, "Arguments", args);
        AddButtons(form, layout);
        if (!Show(form))
            return null;

        // A claude.ai address is turned into a link the Claude app answers to, where that app is installed.
        string typed = target.Text.Trim();
        bool claude = typed.Contains("claude.ai/", StringComparison.OrdinalIgnoreCase) && HasClaude();
        string opens = Launcher.TargetFromText(typed, claude);
        if (opens.Length == 0)
            return null;

        return new LauncherItemConfig
        {
            Name = name.Text.Trim(),
            Target = opens,
            Args = string.IsNullOrWhiteSpace(args.Text) ? null : args.Text.Trim(),
        };
    }

    private static bool HasClaude()
    {
        using var icon = ShellApps.IconForUrl(ClaudeLinks.NewChat, 16);
        return icon != null;
    }

    /// <summary>Picks one of the apps the Start menu lists, with a box to narrow the list. Null when cancelled.</summary>
    public static ShellApp? PickApp()
    {
        using var form = NewForm("Add an app", 420);
        var layout = NewLayout(form);
        var filter = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Type to narrow the list" };
        var list = new ListBox { Dock = DockStyle.Fill, Height = form.LogicalToDeviceUnits(340), IntegralHeight = false, DisplayMember = nameof(ShellApp.Name) };
        layout.Controls.Add(filter);
        layout.SetColumnSpan(filter, 2);
        layout.Controls.Add(list);
        layout.SetColumnSpan(list, 2);
        AddButtons(form, layout);

        IReadOnlyList<ShellApp> apps = [];
        void Fill()
        {
            string text = filter.Text.Trim();
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var app in apps)
            {
                if (text.Length == 0 || app.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))
                    list.Items.Add(app);
            }

            if (list.Items.Count > 0)
                list.SelectedIndex = 0;
            list.EndUpdate();
        }

        // Asking the shell for the list takes a moment, so the window opens first.
        form.Shown += async (_, _) =>
        {
            list.Items.Add(new ShellApp("Reading the list…", ""));
            apps = await Task.Run(ShellApps.StartApps);
            if (!form.IsDisposed)
                Fill();
        };
        filter.TextChanged += (_, _) => Fill();
        filter.KeyDown += (_, e) =>
        {
            // The arrows move through the list without leaving the box.
            if (e.KeyCode is Keys.Down or Keys.Up && list.Items.Count > 0)
            {
                int next = Math.Clamp(list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1), 0, list.Items.Count - 1);
                list.SelectedIndex = next;
                e.Handled = true;
            }
        };
        list.DoubleClick += (_, _) => form.DialogResult = DialogResult.OK;

        return Show(form) && list.SelectedItem is ShellApp { Target.Length: > 0 } picked ? picked : null;
    }

    public static string? PickFile()
    {
        using var owner = NewOwner();
        using var dialog = new OpenFileDialog
        {
            Title = "Add a file or program",
            Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd;*.url|Everything|*.*",
            DereferenceLinks = false,
            CheckFileExists = true,
        };
        return While(() => dialog.ShowDialog(owner)) == DialogResult.OK ? dialog.FileName : null;
    }

    public static string? PickFolder()
    {
        using var owner = NewOwner();
        using var dialog = new FolderBrowserDialog { Description = "Add a folder", UseDescriptionForTitle = true };
        return While(() => dialog.ShowDialog(owner)) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    // A window for a system dialog to belong to, so that it opens in front
    // and near the cursor rather than behind whatever is on screen.
    private static Form NewOwner()
    {
        var owner = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Size = new Size(1, 1),
            Opacity = 0,
            TopMost = true,
        };
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        owner.Location = new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 3);
        owner.Show();
        owner.Activate();
        return owner;
    }

    private static Form NewForm(string title, int width)
    {
        var form = new Form
        {
            Text = title,
            Font = CardFonts.ForWindow(),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = true,
            ShowIcon = false,
            StartPosition = FormStartPosition.Manual,
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            TopMost = true,
            Padding = new Padding(10),
        };
        form.MinimumSize = new Size(form.LogicalToDeviceUnits(width), 0);
        return form;
    }

    private static TableLayoutPanel NewLayout(Form form)
    {
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        form.Controls.Add(layout);
        return layout;
    }

    private static void AddRow(TableLayoutPanel layout, string label, Control control)
    {
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 8, 3) });
        layout.Controls.Add(control);
    }

    private static void AddButtons(Form form, TableLayoutPanel layout)
    {
        // The same size as Save and Cancel in the settings window.
        var size = form.LogicalToDeviceUnits(SettingsForm.ButtonSize);
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = size };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = size };
        var row = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        row.Controls.Add(cancel);
        row.Controls.Add(ok);
        layout.Controls.Add(row);
        layout.SetColumnSpan(row, 2);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
    }

    /// <summary>True while one of these windows is open. All of them are the UI thread's.</summary>
    public static bool Open { get; private set; }

    private static DialogResult While(Func<DialogResult> show)
    {
        bool before = Open;
        Open = true;
        try
        {
            return show();
        }
        finally
        {
            Open = before;
        }
    }

    // Opens on the monitor the cursor is on, a third of the way down.
    private static bool Show(Form form)
    {
        form.Load += (_, _) =>
        {
            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            form.Location = new Point(screen.Left + (screen.Width - form.Width) / 2, screen.Top + (screen.Height - form.Height) / 3);
        };
        form.Shown += (_, _) => form.Activate();
        return While(() => form.ShowDialog()) == DialogResult.OK;
    }
}
