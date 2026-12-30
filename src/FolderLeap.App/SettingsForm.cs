using FolderLeap.Core;

namespace FolderLeap.App;

/// <summary>
/// Archives, shortcut, language and autostart. It edits a copy of the configuration;
/// <see cref="Result"/> is valid only after the dialog returned OK.
/// </summary>
internal sealed class SettingsForm : Form
{
    static readonly string[] LanguageCodes = ["auto", "it", "en"];

    readonly AppConfig _working;
    readonly ListBox _roots = new();
    readonly TextBox _name = new();
    readonly TextBox _hotkey = new();
    readonly ComboBox _language = new();
    readonly CheckBox _autostart = new();
    readonly Button _remove = new();
    bool _updating;

    public SettingsForm(AppConfig current, bool autostart)
    {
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
        ClientSize = new Size(640, 520);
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
        AddRow(layout, Caption("Settings.Hotkey"), SizeType.AutoSize);
        AddRow(layout, _hotkey, SizeType.AutoSize);
        AddRow(layout, Caption("Settings.Language"), SizeType.AutoSize);
        AddRow(layout, _language, SizeType.AutoSize);
        AddRow(layout, Caption("Settings.LanguageNote", gray: true), SizeType.AutoSize);
        AddRow(layout, _autostart, SizeType.AutoSize);
        AddRow(layout, dialogButtons, SizeType.AutoSize);
        Controls.Add(layout);

        RefreshRoots(_working.Roots.Count > 0 ? 0 : -1);
    }

    /// <summary>The edited configuration.</summary>
    public AppConfig Result => _working;

    public bool Autostart => _autostart.Checked;

    static Label Caption(string key, bool gray = false)
    {
        var label = new Label { Text = UiText.Get(key), AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 8, 3, 2) };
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
        _updating = false;
        _name.Enabled = any;
        _remove.Enabled = any;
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

        _working.Roots.Add(new RootConfig
        {
            Id = _working.NewRootId(unique),
            Label = unique,
            Path = path,
            Kind = path.StartsWith(@"\\", StringComparison.Ordinal) ? RootKind.Network : RootKind.Local,
        });
        RefreshRoots(_working.Roots.Count - 1);
    }

    void RemoveRoot()
    {
        int index = _roots.SelectedIndex;
        if (index < 0 || index >= _working.Roots.Count) return;
        _working.Roots.RemoveAt(index);
        RefreshRoots(Math.Min(index, _working.Roots.Count - 1));
    }

    void Confirm()
    {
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
