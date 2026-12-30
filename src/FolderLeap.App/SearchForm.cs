using FolderLeap.Core;

namespace FolderLeap.App;

/// <summary>
/// The search window: a text box and the results under it. All decisions about what to show and what
/// to do are taken in FolderLeap.Core; this class draws rows, reacts to keys and starts drags.
/// </summary>
internal sealed class SearchForm : Form
{
    const int MaxResults = 50;

    readonly Func<Catalog> _catalog;
    readonly Action _refresh;
    readonly FileLog _log;
    readonly Action<string> _notify;
    readonly TextBox _box = new();
    readonly ListBox _list = new();
    readonly Label _info = new();
    readonly Label _status = new();
    readonly Label _hint = new();

    CancellationTokenSource? _work;     // the search or folder reading in progress
    int _generation;                    // results of an older request are discarded
    CatalogView? _searchedView;
    bool _contentMode;                  // showing the content of a folder instead of search results
    DialogTarget? _target;              // the file dialog that was in front when the window was called, if any
    List<ResultItem>? _dragCandidates;  // what a drag would carry, decided when the mouse button goes down
    Point _dragOrigin;
    bool _dragging;
    Font? _boldFont;
    Font? _boldFontBasis;
    float _averageCharWidth;

    /// <param name="notify">Shows a short message when this window is no longer visible.</param>
    public SearchForm(Func<Catalog> catalog, Action refresh, FileLog log, Action<string> notify)
    {
        _catalog = catalog;
        _refresh = refresh;
        _log = log;
        _notify = notify;

        Text = UiText.Get("App.Name");
        Icon = AppIcon.ForWindows;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 11F);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        ControlBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        ClientSize = new Size(820, 520);
        Padding = new Padding(8);

        _box.Dock = DockStyle.Top;
        _box.Font = new Font("Segoe UI", 15F);
        _box.BorderStyle = BorderStyle.FixedSingle;
        _box.TextChanged += (_, _) => OnQueryChanged();

        _info.Dock = DockStyle.Top;
        _info.AutoSize = false;
        _info.Height = 28;
        _info.TextAlign = ContentAlignment.MiddleLeft;
        _info.ForeColor = SystemColors.GrayText;
        _info.AutoEllipsis = true;
        _info.UseMnemonic = false;

        _list.Dock = DockStyle.Fill;
        _list.IntegralHeight = false;
        _list.BorderStyle = BorderStyle.None;
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.SelectionMode = SelectionMode.MultiExtended;     // Ctrl and Shift select several rows, to drag or copy together
        _list.ItemHeight = 30;
        _list.TabStop = false;
        _list.DrawItem += DrawRow;
        _list.DoubleClick += (_, _) => Go(false);
        _list.SelectedIndexChanged += (_, _) => UpdateHint();
        _list.MouseDown += OnListMouseDown;
        _list.MouseMove += OnListMouseMove;
        _list.MouseUp += (_, _) =>
        {
            _dragCandidates = null;
            _box.Focus();
        };

        _status.Dock = DockStyle.Bottom;
        _status.AutoSize = false;
        _status.Height = 28;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.AutoEllipsis = true;
        _status.UseMnemonic = false;
        _status.Visible = false;

        _hint.Dock = DockStyle.Bottom;
        _hint.AutoSize = false;
        _hint.Height = 28;
        _hint.TextAlign = ContentAlignment.MiddleLeft;
        _hint.ForeColor = SystemColors.GrayText;
        _hint.AutoEllipsis = true;
        _hint.UseMnemonic = false;
        _hint.Text = UiText.Get("Search.Hint");

        // Docking is applied from the last control added to the first:
        // hint at the very bottom, status above it, box at the very top, info under it, list in what is left.
        Controls.Add(_list);
        Controls.Add(_info);
        Controls.Add(_box);
        Controls.Add(_status);
        Controls.Add(_hint);
        ActiveControl = _box;
    }

    ResultItem? Selected => _list.SelectedItem as ResultItem;

    List<ResultItem> SelectedRows()
    {
        var rows = new List<ResultItem>();
        foreach (object? row in _list.SelectedItems)
            if (row is ResultItem item) rows.Add(item);
        return rows;
    }

    // ---- showing and hiding -------------------------------------------------------------------

    /// <param name="foreground">The window that was in front when the shortcut was pressed.</param>
    public void ToggleSearch(IntPtr foreground)
    {
        if (Visible && ContainsFocus) HideSearch();
        else ShowSearch(foreground);
    }

    /// <param name="foreground">The window Enter may act on if it is a file dialog; zero for none.</param>
    public void ShowSearch(IntPtr foreground)
    {
        _target = null;
        if (foreground != IntPtr.Zero && foreground != Handle)
        {
            try
            {
                _target = FileDialogs.Inspect(foreground);
            }
            catch (Exception e)
            {
                // Whatever goes wrong while looking at another program's window, searching must still work.
                _log.Write("dialog inspection error " + e.GetType().Name);
            }
        }

        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 3);
        UpdateStatus();
        if (!Visible) Show();
        Activate();
        NativeMethods.SetForegroundWindow(Handle);
        _box.Focus();
        _box.SelectAll();
        StartSearch();      // the index may have changed while the window was hidden
    }

    void HideSearch()
    {
        CancelWork();
        _dragCandidates = null;
        Hide();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitRowsToFont();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitRowsToFont();
    }

    /// <summary>Row heights follow the real font size, whatever the scale of the monitor.</summary>
    void FitRowsToFont()
    {
        int line = Font.Height + 10;
        _info.Height = line;
        _status.Height = line;
        _hint.Height = line;
        _list.ItemHeight = Math.Clamp(Font.Height + 12, 16, 255);
        _list.Invalidate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // While a drag is in progress the window must stay: hiding it would cancel the drag.
        if (Visible && !_dragging) HideSearch();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt+F4 hides the window; the program ends from the tray menu.
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideSearch();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelWork();
            _boldFont?.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---- notifications from the index ---------------------------------------------------------

    /// <summary>Safe to call from any thread.</summary>
    public void NotifyCatalogChanged()
    {
        Action update = () =>
        {
            if (!Visible) return;
            UpdateStatus();
            // Search again only when the index really changed, so a selection is not lost for nothing.
            if (!_contentMode && !ReferenceEquals(_searchedView, _catalog().Current)) StartSearch();
        };
        Post(update);
    }

    /// <summary>The settings changed and a new catalog is in use.</summary>
    public void CatalogReplaced()
    {
        _searchedView = null;
        _contentMode = false;
        SetRows([], "");
        if (Visible)
        {
            UpdateStatus();
            StartSearch();
        }
    }

    void Post(Action action)
    {
        try
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // The window is being closed.
        }
    }

    void UpdateStatus()
    {
        string text = StatusText.Summary(_catalog().GetStatuses(), DateTime.UtcNow);
        _status.Text = text;
        _status.Visible = text.Length > 0;
    }

    /// <summary>The bottom line always says what Enter will do with the selected row.</summary>
    void UpdateHint()
    {
        var kind = _target?.Kind ?? DialogKind.None;
        if (kind == DialogKind.None)
        {
            _hint.Text = UiText.Get(_contentMode ? "Search.HintContent" : "Search.Hint");
            return;
        }
        _hint.Text = UiText.Get(DialogPlanner.HintKey(kind, Selected?.IsDirectory ?? true));
    }

    // ---- searching ----------------------------------------------------------------------------

    void OnQueryChanged()
    {
        _contentMode = false;
        StartSearch();
    }

    void CancelWork()
    {
        _generation++;
        _work?.Cancel();
        _work = null;
    }

    void StartSearch()
    {
        CancelWork();
        _contentMode = false;
        int generation = _generation;
        string query = _box.Text;
        var view = _catalog().Current;
        _searchedView = view;
        if (string.IsNullOrWhiteSpace(query))
        {
            SetRows([], "");
            return;
        }
        var work = new CancellationTokenSource();
        _work = work;
        var token = work.Token;
        Task.Run(() =>
        {
            try
            {
                var result = ResultBuilder.Search(view, query, MaxResults, token);
                Action show = () =>
                {
                    if (generation != _generation) return;
                    string info = result.Items.Count == 0 ? UiText.Get("Search.NoResults")
                        : result.CorrectedQuery is null ? ""
                        : UiText.Format("Search.ResultsFor", result.CorrectedQuery);
                    SetRows(result.Items, info);
                };
                Post(show);
            }
            catch (OperationCanceledException)
            {
                // A newer key press replaced this search.
            }
            catch (Exception e)
            {
                _log.Write("search error " + e.GetType().Name);
            }
        });
    }

    void ShowContent(ResultItem folder)
    {
        CancelWork();
        _contentMode = true;
        int generation = _generation;
        var scanner = _catalog().Scanner;
        string title = UiText.Format("Search.ContentOf", folder.Name);
        SetRows([], UiText.Get("Search.Reading"));
        Task.Run(() =>
        {
            List<ResultItem>? rows = null;
            try
            {
                rows = ResultBuilder.FolderContent(scanner, folder.FullPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Write("folder read error " + e.GetType().Name);
            }
            Action show = () =>
            {
                if (generation != _generation) return;
                if (rows is null) SetRows([], UiText.Get("Error.CannotRead"));
                else SetRows(rows, rows.Count == 0 ? title + "   \u00B7   " + UiText.Get("Search.EmptyFolder") : title);
            };
            Post(show);
        });
    }

    void SetRows(IReadOnlyList<ResultItem> rows, string info)
    {
        _dragCandidates = null;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var row in rows) _list.Items.Add(row);
        _list.EndUpdate();
        if (_list.Items.Count > 0) _list.SetSelected(0, true);
        _info.Text = info;
        UpdateHint();
    }

    void Note(string text) => _info.Text = text;

    // ---- keys ---------------------------------------------------------------------------------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
                HideSearch();
                return true;
            case Keys.Down:
                MoveSelection(1);
                return true;
            case Keys.Up:
                MoveSelection(-1);
                return true;
            case Keys.PageDown:
                MoveSelection(10);
                return true;
            case Keys.PageUp:
                MoveSelection(-10);
                return true;
            case Keys.Enter:
                Go(false);
                return true;
            case Keys.Control | Keys.Enter:
                Go(true);
                return true;
            case Keys.Right:
                // Only when the caret is at the end of the text: otherwise the arrow moves inside the text.
                if (_box.SelectionStart == _box.TextLength && _box.SelectionLength == 0 && Selected is { IsDirectory: true } folder)
                {
                    ShowContent(folder);
                    return true;
                }
                break;
            case Keys.Left:
                if (_contentMode)
                {
                    StartSearch();
                    return true;
                }
                break;
            case Keys.Control | Keys.C:
                // With text selected in the box, Ctrl+C keeps its usual meaning.
                if (_box.SelectionLength == 0 && Selected is not null)
                {
                    CopySelection();
                    return true;
                }
                break;
            case Keys.Control | Keys.Shift | Keys.C:
                if (Selected is { } selected)
                    Note(Shell.CopyText(selected.FullPath) ? UiText.Get("Search.PathCopied") : UiText.Get("Error.Clipboard"));
                return true;
            case Keys.F5:
                _refresh();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>The arrows move one selected row; several rows are selected with the mouse.</summary>
    void MoveSelection(int delta)
    {
        int count = _list.Items.Count;
        if (count == 0) return;
        int next = Math.Clamp(_list.SelectedIndex + delta, 0, count - 1);
        _list.BeginUpdate();
        _list.ClearSelected();
        _list.SetSelected(next, true);
        _list.EndUpdate();

        int visibleRows = Math.Max(1, _list.ClientSize.Height / Math.Max(1, _list.ItemHeight));
        if (next < _list.TopIndex) _list.TopIndex = next;
        else if (next >= _list.TopIndex + visibleRows) _list.TopIndex = next - visibleRows + 1;
    }

    void CopySelection()
    {
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        var paths = new List<string>();
        foreach (var row in rows) paths.Add(row.FullPath);
        if (!Shell.CopyItems(paths))
        {
            Note(UiText.Get("Error.Clipboard"));
            return;
        }
        string done = rows.Count == 1 ? UiText.Get("Search.Copied") : UiText.Format("Search.CopiedMany", rows.Count);
        Note(HasCloudShortcut(rows) ? done + "   \u00B7   " + UiText.Get("Warn.CloudShortcut") : done);
    }

    static bool HasCloudShortcut(List<ResultItem> rows)
    {
        foreach (var row in rows)
            if (!row.IsDirectory && FileKinds.IsCloudShortcut(row.FullPath)) return true;
        return false;
    }

    // ---- Enter --------------------------------------------------------------------------------

    /// <summary>
    /// Enter: act on the file dialog that was in front, or else open the folder in Explorer or the file.
    /// Ctrl+Enter always goes to Explorer, dialog or not.
    /// </summary>
    void Go(bool inExplorer)
    {
        if (Selected is not { } item) return;
        bool exists = item.IsDirectory ? Directory.Exists(item.FullPath) : File.Exists(item.FullPath);
        if (!exists)
        {
            Note(UiText.Get("Error.CannotOpen"));
            _refresh();
            return;
        }
        if (!inExplorer && _target is { } target)
        {
            GoToDialog(target, item);
            return;
        }
        bool ok = inExplorer && !item.IsDirectory ? Shell.SelectInExplorer(item.FullPath) : Shell.Open(item.FullPath);
        if (ok) HideSearch();
        else Note(UiText.Get("Error.CannotOpen"));
    }

    void GoToDialog(DialogTarget target, ResultItem item)
    {
        var plan = DialogPlanner.Plan(target.Kind, item.IsDirectory, item.FullPath);
        HideSearch();
        NativeMethods.SetForegroundWindow(target.Window);

        if (plan.Action == EnterAction.CopyPath)
        {
            // Old-style dialogs, folder pickers, and paths a dialog would misread: nothing is typed, the user pastes.
            bool copied = Shell.CopyText(plan.Folder ?? item.FullPath);
            _notify(UiText.Get(!copied ? "Error.Clipboard" : target.Kind switch
            {
                DialogKind.FolderPicker => "Dialog.Picker.Copied",
                DialogKind.Open => "Dialog.Copied",
                _ => "Dialog.Uncertain.Copied",
            }));
            return;
        }

        if (plan.Action == EnterAction.NavigateByAddressBar)
        {
            // Save dialogs: through the address bar. The name box is not written, no button is pressed.
            string folder = plan.Folder ?? item.FullPath;
            Task.Run(() =>
            {
                DialogRunResult result;
                try
                {
                    result = AddressBarOperator.Run(new Win32AddressBarChannel(target), plan);
                }
                catch (Exception e)
                {
                    _log.Write("dialog error " + e.GetType().Name);
                    result = new DialogRunResult(DialogOutcome.CannotReach);
                }
                _log.Write($"dialog {target.Kind}, {plan.Action}: {result.Outcome}");
                Action report = () => ReportAddressBarResult(result, folder);
                Post(report);
            });
            return;
        }

        // From here on: an Open dialog, through its name box and its confirm button (DialogOperator refuses anything else).
        bool cloudShortcut = plan.Action == EnterAction.ChooseFileInDialog && FileKinds.IsCloudShortcut(item.FullPath);
        string fallbackPath = plan.Action == EnterAction.ChooseFileInDialog ? item.FullPath : plan.Folder ?? item.FullPath;
        Task.Run(() =>
        {
            DialogRunResult result;
            try
            {
                result = DialogOperator.Run(target.CreateChannel(), plan);
            }
            catch (Exception e)
            {
                _log.Write("dialog error " + e.GetType().Name);
                result = new DialogRunResult(DialogOutcome.CannotReach);
            }
            _log.Write($"dialog {target.Kind}, {plan.Action}: {result.Outcome}");
            Action report = () => ReportDialogResult(result, plan.Action, fallbackPath, cloudShortcut);
            Post(report);
        });
    }

    /// <summary>
    /// After moving a Save dialog. Whatever went wrong, the dialog was at most left where it was:
    /// the path goes to the clipboard and the user is told how to finish by hand.
    /// </summary>
    void ReportAddressBarResult(DialogRunResult result, string folder)
    {
        switch (result.Outcome)
        {
            case DialogOutcome.Navigated:
            case DialogOutcome.NavigatedUnverified:
                return;
            case DialogOutcome.NameNotRestored:
                _notify(UiText.Get("Dialog.NameChanged"));
                return;
            case DialogOutcome.ClosedUnexpectedly:
                _notify(UiText.Get("Dialog.Closed"));
                return;
        }
        bool copied = Shell.CopyText(folder);
        string key = result.Outcome switch
        {
            DialogOutcome.CannotReach => "Dialog.CannotReach",
            DialogOutcome.DialogShowsMessage => "Dialog.ShowsMessage",
            _ => "Dialog.Save.Copied",
        };
        _notify(UiText.Get(copied ? key : "Error.Clipboard"));
    }

    void ReportDialogResult(DialogRunResult result, EnterAction action, string fallbackPath, bool cloudShortcut)
    {
        switch (result.Outcome)
        {
            case DialogOutcome.Navigated:
            case DialogOutcome.NavigatedUnverified:
                return;
            case DialogOutcome.FileChosen:
                if (cloudShortcut) _notify(UiText.Get("Warn.CloudShortcut"));
                return;
            case DialogOutcome.NameNotRestored:
                _notify(UiText.Get("Dialog.NameNotRestored"));
                return;
            case DialogOutcome.ClosedUnexpectedly:
                _notify(UiText.Get("Dialog.Closed"));
                return;
            case DialogOutcome.NoAnswer:
                // The name box was left as FolderLeap wrote it, on purpose (see DialogOperator): say so plainly.
                _notify(UiText.Get(action == EnterAction.ChooseFileInDialog ? "Dialog.NoAnswer.File" : "Dialog.NoAnswer.Folder"));
                return;
        }
        // Not done: leave the path on the clipboard so one Ctrl+V finishes the job.
        bool copied = Shell.CopyText(fallbackPath);
        string key = result.Outcome switch
        {
            DialogOutcome.CannotReach => "Dialog.CannotReach",
            DialogOutcome.DialogShowsMessage => "Dialog.ShowsMessage",
            _ => "Dialog.Copied",
        };
        _notify(UiText.Get(copied ? key : "Error.Clipboard"));
    }

    // ---- dragging files into another program --------------------------------------------------

    void OnListMouseDown(object? sender, MouseEventArgs e)
    {
        _dragCandidates = null;
        if (e.Button != MouseButtons.Left) return;
        int index = _list.IndexFromPoint(e.Location);
        if (index < 0 || index >= _list.Items.Count) return;
        if (_list.Items[index] is not ResultItem clicked) return;

        // A drag that starts on a row already selected carries the whole selection; otherwise that row alone.
        var rows = new List<ResultItem>();
        if (ModifierKeys == Keys.None && _list.GetSelected(index)) rows.AddRange(SelectedRows());
        if (!rows.Contains(clicked)) { rows.Clear(); rows.Add(clicked); }
        _dragCandidates = rows;
        _dragOrigin = e.Location;
    }

    void OnListMouseMove(object? sender, MouseEventArgs e)
    {
        if (_dragCandidates is null || _dragging) return;
        if ((e.Button & MouseButtons.Left) == 0) { _dragCandidates = null; return; }
        Size threshold = SystemInformation.DragSize;
        if (Math.Abs(e.X - _dragOrigin.X) < threshold.Width && Math.Abs(e.Y - _dragOrigin.Y) < threshold.Height) return;

        var rows = _dragCandidates;
        _dragCandidates = null;
        var files = new List<string>();
        foreach (var row in rows)
            if (!row.IsDirectory) files.Add(row.FullPath);      // files only: folders are opened, not dropped
        if (files.Count == 0) return;
        if (HasCloudShortcut(rows)) Note(UiText.Get("Warn.CloudShortcut"));

        var data = new DataObject(DataFormats.FileDrop, files.ToArray());
        // Tells the receiving program that a copy is wanted. Together with the Copy-only effect below
        // it makes a move impossible: the original file is never taken away.
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)));

        DragDropEffects effect = DragDropEffects.None;
        _dragging = true;
        try
        {
            effect = _list.DoDragDrop(data, DragDropEffects.Copy);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            _log.Write("drag error " + ex.GetType().Name);
        }
        finally
        {
            _dragging = false;
        }
        // Dropped somewhere, or another window took over meanwhile: the search window has done its job.
        if (effect != DragDropEffects.None || !ContainsFocus) HideSearch();
    }

    // ---- drawing ------------------------------------------------------------------------------

    void DrawRow(object? sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || e.Index >= _list.Items.Count) return;
        if (_list.Items[e.Index] is not ResultItem item) return;

        if (_boldFont is null || !ReferenceEquals(_boldFontBasis, _list.Font))
        {
            _boldFont?.Dispose();
            _boldFontBasis = _list.Font;
            _boldFont = new Font(_list.Font, FontStyle.Bold);
            const string sample = "abcdefghijklmnopqrstuvwxyz ABCDEFGHIJ 0123456789";
            _averageCharWidth = TextRenderer.MeasureText(sample, _boldFont).Width / (float)sample.Length;
        }

        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        Color color = selected ? SystemColors.HighlightText : _list.ForeColor;
        Font font = item.IsDirectory ? _boldFont : _list.Font;      // folders in bold, files in regular
        Rectangle bounds = Rectangle.Inflate(e.Bounds, -8, 0);
        int maxChars = _averageCharWidth > 0 ? Math.Max(10, (int)(bounds.Width / _averageCharWidth)) : 100;
        string text = PathDisplay.Compose(item.DisplayParts, maxChars);
        TextRenderer.DrawText(e.Graphics, text, font, bounds, color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
            | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}
