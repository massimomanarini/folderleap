using System.Text.Json;
using FolderLeap.Core;

namespace FolderLeap.App;

/// <summary>
/// The running program: tray icon, global shortcut, the search window, and the background index.
/// There is no main window; the search window is created once and only shown and hidden.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    readonly string _dataDirectory;
    readonly string _configPath;
    readonly FileLog _log;
    readonly NotifyIcon _tray;
    readonly ContextMenuStrip _menu;
    readonly ToolStripMenuItem _searchMenuItem;
    readonly HotkeyWindow _hotkeyWindow;
    readonly SearchForm _searchForm;
    AppConfig _config;
    Catalog _catalog;
    IndexService _service;
    readonly DateTime _startedUtc = DateTime.UtcNow;
    bool _settingsOpen;

    public TrayApp(string dataDirectory, FileLog log)
    {
        _dataDirectory = dataDirectory;
        _configPath = Path.Combine(dataDirectory, "config.json");
        _log = log;

        string? configError = null;
        bool firstRun = !File.Exists(_configPath);
        try
        {
            _config = AppConfig.Load(_configPath);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            _config = new AppConfig();
            configError = e.Message;
        }
        UiText.SetLanguage(_config.Language);

        _log.Write($"start: version {AppInfo.Version}, {_config.Roots.Count} archives");
        StartIndexing(out _catalog, out _service, atProgramStart: true);

        _searchForm = new SearchForm(() => _catalog, () => _service.GetStatuses(), folders => _service.RequestFreshen(folders),
            () => _service.RefreshNow(), _log, Notify, looking => _service.SetAttention(looking));
        _ = _searchForm.Handle;         // create the window now, hidden: the shortcut only has to show it
        _catalog.Changed += OnCatalogChanged;

        _searchMenuItem = new ToolStripMenuItem(SearchMenuText(), null, (_, _) =>
        {
            if (!_settingsOpen) _searchForm.ShowSearch(IntPtr.Zero);
        });
        _menu = new ContextMenuStrip();
        _menu.Items.Add(_searchMenuItem);
        _menu.Items.Add(new ToolStripMenuItem(UiText.Get("Tray.Refresh"), null, (_, _) => _service.RefreshNow()));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem(UiText.Get("Tray.Settings"), null, (_, _) => ShowSettings(false)));
        _menu.Items.Add(new ToolStripMenuItem(UiText.Get("Tray.OpenDataFolder"), null, (_, _) => Shell.Open(_dataDirectory)));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem(UiText.Get("Tray.Exit"), null, (_, _) => ExitThread()));

        _tray = new NotifyIcon
        {
            Icon = AppIcon.ForTray,
            Text = UiText.Get("App.Name"),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && !_settingsOpen) _searchForm.ShowSearch(IntPtr.Zero);
        };

        _hotkeyWindow = new HotkeyWindow();
        _hotkeyWindow.Pressed += (_, _) =>
        {
            // While the settings dialog is open every other window is disabled: do not show a dead search box.
            // The window in front right now is the one Enter may act on (a file dialog): note it before ours shows.
            if (!_settingsOpen) _searchForm.ToggleSearch(NativeMethods.GetForegroundWindow());
        };
        bool hotkeyOk = RegisterHotkey();

        // Messages and the first-run settings window wait until the message loop is running.
        Action afterStart = () =>
        {
            if (configError is not null)
                MessageBox.Show(UiText.Format("Error.ConfigUnreadable", configError), UiText.Get("App.Name"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (!hotkeyOk) ShowHotkeyProblem();
            if (_config.Roots.Count == 0) ShowSettings(firstRun);
        };
        _searchForm.BeginInvoke(afterStart);
    }

    /// <summary>A short message near the clock, for when the search window is no longer on screen.</summary>
    void Notify(string text)
    {
        try
        {
            _tray.ShowBalloonTip(8000, UiText.Get("App.Name"), text, ToolTipIcon.Info);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            _log.Write("notification not shown, " + e.GetType().Name);
        }
    }

    string SearchMenuText() => UiText.Format("Tray.Search", _config.Hotkey);

    /// <param name="atProgramStart">
    /// False after a change of settings: archives that are the same as before continue from what is saved
    /// (index, unfinished indexing, time of the last scan) and are not scanned again for that.
    /// </param>
    void StartIndexing(out Catalog catalog, out IndexService service, bool atProgramStart)
    {
        var filter = new NameFilter(_config.ExcludeNames);
        List<RootConfig> roots = _config.Roots;
        Action<string> log = _log.Write;
        var catalogOptions = new CatalogOptions();
        catalogOptions.Walk.FolderTimeout = TimeSpan.FromSeconds(Math.Max(1, _config.FolderTimeoutSeconds));
        try
        {
            catalog = new Catalog(roots, _dataDirectory, filter, null, null, log, catalogOptions);
        }
        catch (ArgumentException)
        {
            // A configuration edited by hand with invalid roots: start without archives; Settings explains why.
            _log.Write("configuration has invalid roots");
            roots = [];
            catalog = new Catalog(roots, _dataDirectory, filter, null, null, log, catalogOptions);
        }
        catalog.LoadSaved();
        var options = new IndexServiceOptions
        {
            MinScanInterval = TimeSpan.FromMinutes(Math.Max(1, _config.MinScanIntervalMinutes)),
            RestingDelay = TimeSpan.FromSeconds(Math.Max(1, _config.UpdateWhenClosedSeconds)),
        };
        service = new IndexService(catalog, roots, filter, options, log, null, atProgramStart);
        service.Start();
    }

    /// <summary>The state of every archive as text. Without labels it holds no name at all and can be sent as it is.</summary>
    string Diagnostics(bool withLabels) =>
        DiagnosticsReport.Build(_service.GetStatuses(), DateTime.UtcNow, _startedUtc, _log.Tail(40), withLabels);

    void RestartIndexing()
    {
        _catalog.Changed -= OnCatalogChanged;
        _service.Dispose();         // saves what is not saved yet: the new catalog starts from there
        _log.Write($"settings changed: {_config.Roots.Count} archives");
        StartIndexing(out _catalog, out _service, atProgramStart: false);
        _catalog.Changed += OnCatalogChanged;
        _service.SetAttention(_searchForm.Visible);
        _searchForm.CatalogReplaced();
    }

    // Called on scan threads: the form moves the work to the user interface thread.
    void OnCatalogChanged() => _searchForm.NotifyCatalogChanged();

    bool RegisterHotkey()
    {
        _hotkeyWindow.Unregister();
        return Hotkey.TryParse(_config.Hotkey, out var hotkey) && _hotkeyWindow.Register(hotkey);
    }

    void ShowHotkeyProblem() =>
        MessageBox.Show(UiText.Format("Error.HotkeyInUse", _config.Hotkey), UiText.Get("App.Name"),
            MessageBoxButtons.OK, MessageBoxIcon.Warning);

    void ShowSettings(bool firstRun)
    {
        if (_settingsOpen) return;
        _settingsOpen = true;
        try
        {
            using var form = new SettingsForm(_config, firstRun || Shell.IsAutostartEnabled(),
                () => _service.GetStatuses(), Diagnostics, () => _service.RefreshNow());
            if (form.ShowDialog() != DialogResult.OK) return;

            var changes = ConfigChanges.Compare(_config, form.Result);
            _config = form.Result;
            try
            {
                _config.Save(_configPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(UiText.Get("Error.Settings.Save"), UiText.Get("App.Name"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Shell.SetAutostart(form.Autostart);
            // Indexing is disturbed only by what concerns it: a new shortcut or language changes nothing there.
            if (changes.RestartIndexing) RestartIndexing();
            else if (changes.ScheduleChanged)
                foreach (var root in _config.Roots) _service.SetSchedule(root.Id, root.Mode, root.DailyTime);
            _searchMenuItem.Text = SearchMenuText();
            if (!RegisterHotkey()) ShowHotkeyProblem();
        }
        finally
        {
            _settingsOpen = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _hotkeyWindow.Dispose();
            _catalog.Changed -= OnCatalogChanged;
            _service.Dispose();
            _searchForm.Dispose();
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
