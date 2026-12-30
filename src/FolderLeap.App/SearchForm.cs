using FolderLeap.Core;

namespace FolderLeap.App;

/// <summary>
/// The search window: a text box and the results under it. All decisions about what to show are
/// taken in FolderLeap.Core; this class only draws rows and reacts to keys.
/// </summary>
internal sealed class SearchForm : Form
{
    const int MaxResults = 50;

    readonly Func<Catalog> _catalog;
    readonly Action _refresh;
    readonly FileLog _log;
    readonly TextBox _box = new();
    readonly ListBox _list = new();
    readonly Label _info = new();
    readonly Label _status = new();
    readonly Label _hint = new();

    CancellationTokenSource? _work;     // the search or folder reading in progress
    int _generation;                    // results of an older request are discarded
    CatalogView? _searchedView;
    bool _contentMode;                  // showing the content of a folder instead of search results
    Font? _boldFont;
    Font? _boldFontBasis;
    float _averageCharWidth;

    public SearchForm(Func<Catalog> catalog, Action refresh, FileLog log)
    {
        _catalog = catalog;
        _refresh = refresh;
        _log = log;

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
        _list.ItemHeight = 30;
        _list.TabStop = false;
        _list.DrawItem += DrawRow;
        _list.DoubleClick += (_, _) => Go(false);
        _list.MouseUp += (_, _) => _box.Focus();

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

    // ---- showing and hiding -------------------------------------------------------------------

    public void ToggleSearch()
    {
        if (Visible && ContainsFocus) HideSearch();
        else ShowSearch();
    }

    public void ShowSearch()
    {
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
        if (Visible) HideSearch();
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
        _hint.Text = UiText.Get("Search.Hint");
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
        _hint.Text = UiText.Get("Search.HintContent");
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
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var row in rows) _list.Items.Add(row);
        _list.EndUpdate();
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _info.Text = info;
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
                if (_box.SelectionLength == 0 && Selected is { } item)
                {
                    Note(Shell.CopyItem(item.FullPath) ? UiText.Get("Search.Copied") : UiText.Get("Error.Clipboard"));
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

    void MoveSelection(int delta)
    {
        int count = _list.Items.Count;
        if (count == 0) return;
        _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + delta, 0, count - 1);
    }

    /// <summary>Enter: open the folder in Explorer or the file. Ctrl+Enter on a file: show it in its folder.</summary>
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
        bool ok = inExplorer && !item.IsDirectory ? Shell.SelectInExplorer(item.FullPath) : Shell.Open(item.FullPath);
        if (ok) HideSearch();
        else Note(UiText.Get("Error.CannotOpen"));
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
