using FolderLeap.Core;

namespace FolderLeap.App;

/// <summary>
/// Archives with their update mode, shortcut, language and autostart, a Diagnostics page and an About page.
/// It edits a copy of the configuration;
/// <see cref="Result"/> is valid only after the dialog returned OK.
/// </summary>
internal sealed class SettingsForm : Form
{
    static readonly string[] LanguageCodes = ["auto", "it", "en"];
    static readonly UpdateMode[] Modes = [UpdateMode.Automatic, UpdateMode.Frequent, UpdateMode.Daily, UpdateMode.Manual];

    readonly AppConfig _working;
    readonly ListBox _roots = new();
    readonly TextBox _name = new();
    readonly TextBox _hotkey = new();
    readonly ComboBox _language = new();
    readonly CheckBox _autostart = new();
    readonly Button _remove = new();
    readonly ComboBox _mode = new();
    readonly Label _at = new();
    readonly DateTimePicker _time = new();
    readonly Label _modeHelp = new();
    readonly Label _freshness = new();
    readonly TextBox _diagnostics = new();
    readonly Label _diagnosticsNote = new();
    readonly Label _exclusionNote = new();
    readonly TextBox _excludeNames = new();
    readonly ComboBox _exclusionArchive = new();
    readonly TextBox _excludeFolders = new();
    readonly Label _suggestion = new();
    readonly Button _suggestionButton = new();
    readonly Dictionary<string, List<string>> _proposed = new(StringComparer.OrdinalIgnoreCase);     // by archive folder, asked once
    int _exclusionIndex = -1;       // the archive whose folders are in the box
    readonly System.Windows.Forms.Timer _clock = new() { Interval = 2000 };
    readonly AppConfig _current;
    readonly Func<List<RootStatus>> _statuses;
    readonly Func<bool, string> _report;
    bool _updating;

    /// <param name="statuses">The state of the archives in use now, for the line under the update mode.</param>
    /// <param name="report">The diagnostics text: with the names of the archives for the screen, without for copying.</param>
    /// <param name="refresh">Scans every archive now.</param>
    public SettingsForm(AppConfig current, bool autostart, Func<List<RootStatus>> statuses, Func<bool, string> report, Action refresh)
    {
        _current = current;
        _statuses = statuses;
        _report = report;
        _working = AppConfig.Parse(current.ToJson());      // a deep copy, unknown settings included

        Text = UiText.Get("Settings.Title");
        Icon = AppIcon.ForWindows;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(680, 680);
        Padding = new Padding(12);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        _roots.Dock = DockStyle.Fill;
        _roots.IntegralHeight = false;
        _roots.HorizontalScrollbar = true;
        _roots.SelectedIndexChanged += (_, _) => OnRootSelected();

        var add = new Button { Text = UiText.Get("Settings.Add"), AutoSize = true };
        add.Click += (_, _) => AddRoot();
        _remove.Text = UiText.Get("Settings.Remove");
        _remove.AutoSize = true;
        _remove.Click += (_, _) => RemoveRoot();
        var rootButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        rootButtons.Controls.Add(add);
        rootButtons.Controls.Add(_remove);

        _name.Dock = DockStyle.Fill;
        _name.TextChanged += (_, _) => OnNameEdited();
        _hotkey.Dock = DockStyle.Fill;
        _hotkey.Text = _working.Hotkey;

        // How the selected archive is kept up to date: one list, already on Automatic, and one line that says what the choice does.
        _mode.DropDownStyle = ComboBoxStyle.DropDownList;
        _mode.Width = 240;
        foreach (var mode in Modes) _mode.Items.Add(StatusText.ModeName(mode));
        _mode.SelectedIndexChanged += (_, _) => OnModeEdited();
        _at.Text = UiText.Get("Settings.UpdateTime");
        _at.AutoSize = true;
        _at.Margin = new Padding(8, 7, 3, 0);
        _time.Format = DateTimePickerFormat.Custom;
        _time.CustomFormat = "HH:mm";
        _time.ShowUpDown = true;
        _time.Width = 90;
        _time.ValueChanged += (_, _) => OnModeEdited();
        var updateRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        var updateCaption = Caption("Settings.Update");
        updateCaption.Margin = new Padding(3, 7, 3, 0);
        updateRow.Controls.Add(updateCaption);
        updateRow.Controls.Add(_mode);
        updateRow.Controls.Add(_at);
        updateRow.Controls.Add(_time);
        foreach (var label in new[] { _modeHelp, _freshness, _exclusionNote })
        {
            label.AutoSize = true;
            label.UseMnemonic = false;
            label.MaximumSize = new Size(620, 0);       // wraps instead of running out of the window
            label.Margin = new Padding(3, 2, 3, 2);
        }
        _modeHelp.ForeColor = SystemColors.GrayText;

        _language.Dock = DockStyle.Fill;
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Items.Add(UiText.Get("Settings.Language.Auto"));
        _language.Items.Add("Italiano");
        _language.Items.Add("English");
        int languageIndex = Array.IndexOf(LanguageCodes, (_working.Language ?? "auto").Trim().ToLowerInvariant());
        _language.SelectedIndex = languageIndex < 0 ? 0 : languageIndex;

        _autostart.Text = UiText.Get("Settings.Autostart");
        _autostart.AutoSize = true;
        _autostart.Checked = autostart;

        var ok = new Button { Text = UiText.Get("Settings.Ok"), AutoSize = true };
        ok.Click += (_, _) => Confirm();
        var cancel = new Button { Text = UiText.Get("Settings.Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var dialogButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
        };
        dialogButtons.Controls.Add(cancel);
        dialogButtons.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = cancel;

        AddRow(layout, Caption("Settings.Roots"), SizeType.AutoSize);
        AddRow(layout, _roots, SizeType.Percent);
        AddRow(layout, rootButtons, SizeType.AutoSize);
        AddRow(layout, Caption("Settings.Name"), SizeType.AutoSize);
        AddRow(layout, _name, SizeType.AutoSize);
        AddRow(layout, updateRow, SizeType.AutoSize);
        AddRow(layout, _modeHelp, SizeType.AutoSize);
        AddRow(layout, _freshness, SizeType.AutoSize);
        AddRow(layout, _exclusionNote, SizeType.AutoSize);
        AddRow(layout, Caption("Settings.Hotkey"), SizeType.AutoSize);
        AddRow(layout, _hotkey, SizeType.AutoSize);
        AddRow(layout, Caption("Settings.Language"), SizeType.AutoSize);
        AddRow(layout, _language, SizeType.AutoSize);
        AddRow(layout, Caption("Settings.LanguageNote", gray: true), SizeType.AutoSize);
        AddRow(layout, _autostart, SizeType.AutoSize);

        var general = new TabPage(UiText.Get("Settings.Tab.General")) { Padding = new Padding(10), UseVisualStyleBackColor = true };
        general.Controls.Add(layout);
        var exclusions = new TabPage(UiText.Get("Settings.Tab.Exclusions")) { Padding = new Padding(10), UseVisualStyleBackColor = true };
        exclusions.Controls.Add(BuildExclusionsPage());
        var diagnostics = new TabPage(UiText.Get("Settings.Tab.Diagnostics")) { Padding = new Padding(10), UseVisualStyleBackColor = true };
        diagnostics.Controls.Add(BuildDiagnosticsPage(refresh));
        var about = new TabPage(UiText.Get("Settings.Tab.About")) { Padding = new Padding(10), UseVisualStyleBackColor = true };
        about.Controls.Add(BuildAboutPage());
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(general);
        tabs.TabPages.Add(exclusions);
        tabs.TabPages.Add(diagnostics);
        tabs.TabPages.Add(about);
        tabs.SelectedIndexChanged += (_, _) =>
        {
            if (tabs.SelectedTab == diagnostics) ShowDiagnostics();
            // Leaving the page keeps what was typed there; coming to it shows the archive selected in General.
            if (tabs.SelectedTab == exclusions) ShowExclusions(_roots.SelectedIndex >= 0 ? _roots.SelectedIndex : _exclusionIndex);
            else KeepExclusions();
        };
        _clock.Tick += (_, _) => ShowFreshness();
        _clock.Start();

        // The tabs take the space; OK and Cancel stay below them, whichever tab is shown.
        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        AddRow(frame, tabs, SizeType.Percent);
        AddRow(frame, dialogButtons, SizeType.AutoSize);
        Controls.Add(frame);

        RefreshRoots(_working.Roots.Count > 0 ? 0 : -1);
    }

    /// <summary>The edited configuration.</summary>
    public AppConfig Result => _working;

    public bool Autostart => _autostart.Checked;

    protected override void Dispose(bool disposing)
    {
        if (disposing) _clock.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>
    /// What is left out: names, valid for every archive, and folders of one archive. Plain text boxes, one
    /// entry per line: what is there is what is left out, and deleting a line brings a folder back.
    /// The rules themselves, and the folders proposed for a system disk, are in Core
    /// (<see cref="NameFilter"/>, <see cref="SuggestedExclusions"/>).
    /// </summary>
    Control BuildExclusionsPage()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        foreach (var box in new[] { _excludeNames, _excludeFolders })
        {
            box.Multiline = true;
            box.AcceptsReturn = true;
            box.WordWrap = false;
            box.ScrollBars = ScrollBars.Vertical;
            box.Dock = DockStyle.Fill;
        }
        _excludeNames.Text = ExclusionText.ToText(_working.ExcludeNames);
        _excludeFolders.Leave += (_, _) => { KeepExclusions(); ShowSuggestion(); };

        _exclusionArchive.DropDownStyle = ComboBoxStyle.DropDownList;
        _exclusionArchive.Dock = DockStyle.Fill;
        _exclusionArchive.SelectedIndexChanged += (_, _) =>
        {
            if (!_updating) ShowExclusions(_exclusionArchive.SelectedIndex);
        };

        _suggestion.AutoSize = true;
        _suggestion.UseMnemonic = false;
        _suggestion.MaximumSize = new Size(620, 0);
        _suggestion.Margin = new Padding(3, 8, 3, 2);
        _suggestionButton.Text = UiText.Get("Excl.SuggestButton");
        _suggestionButton.AutoSize = true;
        _suggestionButton.Click += (_, _) => AddSuggested();

        var namesCaption = Caption("Excl.Names");
        namesCaption.MaximumSize = new Size(620, 0);
        var foldersHelp = Caption("Excl.FoldersHelp", gray: true);
        foldersHelp.MaximumSize = new Size(620, 0);

        AddRow(page, namesCaption, SizeType.AutoSize);
        AddRow(page, _excludeNames, SizeType.Percent);
        AddRow(page, Caption("Excl.Archive"), SizeType.AutoSize);
        AddRow(page, _exclusionArchive, SizeType.AutoSize);
        AddRow(page, _excludeFolders, SizeType.Percent);
        AddRow(page, foldersHelp, SizeType.AutoSize);
        AddRow(page, _suggestion, SizeType.AutoSize);
        AddRow(page, _suggestionButton, SizeType.AutoSize);
        return page;
    }

    /// <summary>
    /// The folders proposed for an archive: asked once for each folder while this window is open. The disk
    /// is looked at from another thread, for a short time only (<see cref="SuggestedExclusions.ForDisk"/>).
    /// </summary>
    List<string> Proposed(RootConfig root)
    {
        if (!_proposed.TryGetValue(root.Path, out var proposed))
            _proposed[root.Path] = proposed = SuggestedExclusions.ForDisk(root.Path, TimeSpan.FromSeconds(1.5));
        return proposed;
    }

    /// <summary>Puts what is typed in the Exclusions page into the configuration being edited.</summary>
    void KeepExclusions()
    {
        _working.ExcludeNames = ExclusionText.ParseNames(_excludeNames.Text);
        if (_exclusionIndex >= 0 && _exclusionIndex < _working.Roots.Count)
        {
            var root = _working.Roots[_exclusionIndex];
            root.ExcludeFolders = ExclusionText.ParseFolders(_excludeFolders.Text, root.Path);
        }
    }

    /// <summary>Shows the folders left out of one archive.</summary>
    void ShowExclusions(int index)
    {
        KeepExclusions();
        bool any = index >= 0 && index < _working.Roots.Count;
        _exclusionIndex = any ? index : -1;
        _updating = true;
        if (_exclusionArchive.Items.Count == _working.Roots.Count) _exclusionArchive.SelectedIndex = _exclusionIndex;
        _updating = false;
        _excludeFolders.Enabled = any;
        _excludeFolders.Text = any ? ExclusionText.ToText(_working.Roots[index].ExcludeFolders) : "";
        ShowSuggestion();
    }

    void ShowSuggestion()
    {
        List<string> missing = [];
        bool any = _exclusionIndex >= 0 && _exclusionIndex < _working.Roots.Count;
        if (any)
        {
            var root = _working.Roots[_exclusionIndex];
            missing = SuggestedExclusions.Missing(root, Proposed(root));
        }
        // The folders are listed under the sentence: the user sees what the button would leave out before pressing it.
        _suggestion.Text = any ? ExclusionText.Offer(missing) : UiText.Get("Excl.NoArchive");
        _suggestionButton.Visible = missing.Count > 0;
        ShowExclusionNote();
    }

    void AddSuggested()
    {
        KeepExclusions();
        if (_exclusionIndex < 0 || _exclusionIndex >= _working.Roots.Count) return;
        var root = _working.Roots[_exclusionIndex];
        root.ExcludeFolders.AddRange(SuggestedExclusions.Missing(root, Proposed(root)));
        _excludeFolders.Text = ExclusionText.ToText(root.ExcludeFolders);
        ShowSuggestion();
    }

    /// <summary>The line in General that says whether the selected archive leaves folders out, or could.</summary>
    void ShowExclusionNote()
    {
        int index = _roots.SelectedIndex;
        string text = "";
        if (index >= 0 && index < _working.Roots.Count)
        {
            var root = _working.Roots[index];
            text = ExclusionText.Note(root, SuggestedExclusions.Missing(root, Proposed(root)).Count);
        }
        if (_exclusionNote.Text != text) _exclusionNote.Text = text;
    }

    /// <summary>
    /// What the program is doing with each archive, as text, and a button that copies it without any name
    /// of archive, folder or file. The text itself is built in Core (<see cref="DiagnosticsReport"/>).
    /// </summary>
    Control BuildDiagnosticsPage(Action refresh)
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        var intro = Plain(UiText.Get("Diag.Intro"));
        intro.MaximumSize = new Size(620, 0);

        _diagnostics.Multiline = true;
        _diagnostics.ReadOnly = true;
        _diagnostics.WordWrap = false;
        _diagnostics.ScrollBars = ScrollBars.Both;
        _diagnostics.Dock = DockStyle.Fill;
        _diagnostics.Font = new Font("Consolas", 9F);
        _diagnostics.BackColor = SystemColors.Window;

        var copy = new Button { Text = UiText.Get("Diag.Copy"), AutoSize = true };
        copy.Click += (_, _) =>
        {
            // Built again without the names of the archives: what is copied can be sent as it is.
            bool copied = Shell.CopyText(_report(false));
            _diagnosticsNote.Text = UiText.Get(copied ? "Diag.Copied" : "Error.Clipboard");
            ShowDiagnostics();
        };
        var update = new Button { Text = UiText.Get("Diag.Refresh"), AutoSize = true };
        update.Click += (_, _) =>
        {
            refresh();
            _diagnosticsNote.Text = "";
            ShowDiagnostics();
        };
        _diagnosticsNote.AutoSize = true;
        _diagnosticsNote.UseMnemonic = false;
        _diagnosticsNote.Margin = new Padding(8, 7, 3, 0);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        buttons.Controls.Add(copy);
        buttons.Controls.Add(update);
        buttons.Controls.Add(_diagnosticsNote);

        AddRow(page, intro, SizeType.AutoSize);
        AddRow(page, _diagnostics, SizeType.Percent);
        AddRow(page, buttons, SizeType.AutoSize);
        return page;
    }

    void ShowDiagnostics()
    {
        try
        {
            _diagnostics.Text = _report(true);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            _diagnostics.Text = e.GetType().Name;
        }
    }

    /// <summary>The line under the update mode: how fresh the selected archive is and when it is checked next.</summary>
    void ShowFreshness()
    {
        int index = _roots.SelectedIndex;
        string text = "";
        if (index >= 0 && index < _working.Roots.Count)
        {
            var root = _working.Roots[index];
            // Only for an archive that is in use now with the same folder: a new one has no state yet.
            bool inUse = _current.Roots.Any(r => r.Id == root.Id && string.Equals(r.Path, root.Path, StringComparison.Ordinal));
            var status = inUse ? _statuses().FirstOrDefault(s => s.Id == root.Id) : null;
            text = status is null ? UiText.Get("Fresh.New") : StatusText.Freshness(status, DateTime.UtcNow);
        }
        if (_freshness.Text != text) _freshness.Text = text;
    }

    /// <summary>Who made the program and where to find it. All values come from <see cref="AppInfo"/>.</summary>
    Control BuildAboutPage()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var picture = new PictureBox { Size = new Size(64, 64), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(3, 3, 3, 8) };
        try
        {
            using var large = new Icon(AppIcon.ForWindows, new Size(256, 256));
            picture.Image = large.ToBitmap();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            // Without the picture the page is still complete.
        }

        var title = new Label
        {
            Text = AppInfo.Name,
            AutoSize = true,
            UseMnemonic = false,
            Font = new Font(Font.FontFamily, Font.Size * 1.6F, FontStyle.Bold),
        };

        AddRow(page, picture, SizeType.AutoSize);
        AddRow(page, title, SizeType.AutoSize);
        AddRow(page, Plain(UiText.Format("About.Version", AppInfo.Version)), SizeType.AutoSize);
        AddRow(page, Plain(UiText.Get("About.Description")), SizeType.AutoSize);
        AddRow(page, Caption(UiText.Format("About.Developer", AppInfo.Developer), translate: false), SizeType.AutoSize);
        AddRow(page, LinkRow("About.Email", AppInfo.Email, AppInfo.MailtoUrl), SizeType.AutoSize);
        AddRow(page, LinkRow("About.LinkedIn", AppInfo.LinkedInUrl, AppInfo.LinkedInUrl), SizeType.AutoSize);
        AddRow(page, LinkRow("About.Source", AppInfo.RepositoryUrl, AppInfo.RepositoryUrl), SizeType.AutoSize);
        AddRow(page, LinkRow("About.License", AppInfo.LicenseName, AppInfo.LicenseUrl), SizeType.AutoSize);
        var note = Caption("About.NoNetwork", gray: true);
        note.MaximumSize = new Size(560, 0);        // wraps instead of running out of the window
        AddRow(page, note, SizeType.AutoSize);
        AddRow(page, new Label { AutoSize = true }, SizeType.Percent);     // filler: keeps the rows at the top
        return page;
    }

    static Label Plain(string text) => new() { Text = text, AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 2, 3, 2) };

    /// <summary>A caption followed by a link that opens <paramref name="address"/> when clicked, and only then.</summary>
    Control LinkRow(string captionKey, string shown, string address)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        var link = new LinkLabel { Text = shown, AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 2, 3, 2) };
        link.LinkClicked += (_, _) => OpenAddress(address);
        row.Controls.Add(Plain(UiText.Get(captionKey)));
        row.Controls.Add(link);
        return row;
    }

    void OpenAddress(string address)
    {
        // Handed to Windows, which starts the default browser or mail program. Nothing is sent by FolderLeap.
        if (Shell.Open(address)) return;
        string shown = address.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? address["mailto:".Length..] : address;
        MessageBox.Show(this, UiText.Format("Error.CannotOpenLink", shown), UiText.Get("Settings.Title"),
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    static Label Caption(string key, bool gray = false, bool translate = true)
    {
        var label = new Label
        {
            Text = translate ? UiText.Get(key) : key,
            AutoSize = true,
            UseMnemonic = false,
            Margin = new Padding(3, 8, 3, 2),
        };
        if (gray) label.ForeColor = SystemColors.GrayText;
        return label;
    }

    static void AddRow(TableLayoutPanel layout, Control control, SizeType sizeType)
    {
        layout.RowCount++;
        layout.RowStyles.Add(sizeType == SizeType.Percent ? new RowStyle(SizeType.Percent, 100F) : new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(control, 0, layout.RowCount - 1);
    }

    static string Describe(RootConfig root) => root.Label + "   \u2014   " + root.Path;

    void RefreshRoots(int select)
    {
        _updating = true;
        _roots.BeginUpdate();
        _roots.Items.Clear();
        foreach (var root in _working.Roots) _roots.Items.Add(Describe(root));
        _roots.EndUpdate();
        _roots.SelectedIndex = select >= 0 && select < _roots.Items.Count ? select : -1;
        _exclusionArchive.Items.Clear();
        foreach (var root in _working.Roots) _exclusionArchive.Items.Add(root.Label);
        _updating = false;
        OnRootSelected();
    }

    void OnRootSelected()
    {
        if (_updating) return;
        int index = _roots.SelectedIndex;
        bool any = index >= 0 && index < _working.Roots.Count;
        _updating = true;
        _name.Text = any ? _working.Roots[index].Label : "";
        var mode = any ? _working.Roots[index].Mode : UpdateMode.Automatic;
        _mode.SelectedIndex = Array.IndexOf(Modes, mode);
        var time = any ? _working.Roots[index].DailyTime : new TimeOnly(13, 0);
        _time.Value = DateTime.Today.AddHours(time.Hour).AddMinutes(time.Minute);
        _updating = false;
        _name.Enabled = any;
        _remove.Enabled = any;
        _mode.Enabled = any;
        ShowMode(mode, any);
        ShowFreshness();
        ShowExclusionNote();
    }

    void ShowMode(UpdateMode mode, bool any)
    {
        _at.Visible = _time.Visible = any && mode == UpdateMode.Daily;
        _modeHelp.Text = any ? StatusText.ModeHelp(mode) : "";
    }

    void OnModeEdited()
    {
        if (_updating) return;
        int index = _roots.SelectedIndex;
        if (index < 0 || index >= _working.Roots.Count || _mode.SelectedIndex < 0) return;
        var root = _working.Roots[index];
        root.Mode = Modes[_mode.SelectedIndex];
        root.UpdateTime = _time.Value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        ShowMode(root.Mode, true);
    }

    void OnNameEdited()
    {
        if (_updating) return;
        int index = _roots.SelectedIndex;
        if (index < 0 || index >= _working.Roots.Count) return;
        _working.Roots[index].Label = _name.Text.Trim();
        _updating = true;
        _roots.Items[index] = Describe(_working.Roots[index]);
        _roots.SelectedIndex = index;
        if (index < _exclusionArchive.Items.Count) _exclusionArchive.Items[index] = _working.Roots[index].Label;
        _updating = false;
    }

    void AddRoot()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = UiText.Get("Settings.PickFolder"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dialog.SelectedPath)) return;

        string path = dialog.SelectedPath;
        string label = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        if (string.IsNullOrWhiteSpace(label)) label = path;
        string unique = label;
        for (int n = 2; _working.Roots.Any(r => string.Equals(r.Label, unique, StringComparison.OrdinalIgnoreCase)); n++)
            unique = label + " " + n;

        var added = new RootConfig
        {
            Id = _working.NewRootId(unique),
            Label = unique,
            Path = path,
            Kind = path.StartsWith(@"\\", StringComparison.Ordinal) ? RootKind.Network : RootKind.Local,
        };
        // A whole disk, or a folder with the Windows or user profile folders inside: the system and
        // temporary folders are left out from the start. The line under the archive says so, and the
        // Exclusions page shows them and lets the user bring them back.
        added.ExcludeFolders = [.. Proposed(added)];
        KeepExclusions();
        _working.Roots.Add(added);
        RefreshRoots(_working.Roots.Count - 1);
    }

    void RemoveRoot()
    {
        int index = _roots.SelectedIndex;
        if (index < 0 || index >= _working.Roots.Count) return;
        KeepExclusions();
        _exclusionIndex = -1;       // the numbers of the archives change
        _working.Roots.RemoveAt(index);
        RefreshRoots(Math.Min(index, _working.Roots.Count - 1));
    }

    void Confirm()
    {
        KeepExclusions();
        _working.Hotkey = _hotkey.Text.Trim();
        int language = _language.SelectedIndex;
        _working.Language = LanguageCodes[language < 0 ? 0 : language];

        var problems = _working.Validate();
        if (Hotkey.TryParse(_working.Hotkey, out var hotkey) && hotkey.ClashesWithAltGr) problems.Add("hotkey.altgr");
        if (problems.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, StatusText.Problems(problems)),
                UiText.Get("Settings.Title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }
}
