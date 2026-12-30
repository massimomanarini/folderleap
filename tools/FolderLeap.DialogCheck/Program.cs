using FolderLeap.App;
using FolderLeap.Core;

namespace FolderLeap.DialogCheck;

/// <summary>
/// Tries the file dialog code on real Windows dialogs, which is the only place where it can be tried.
///
///   (no arguments)   1. Open dialog: the way the application uses today (must pass).
///                    2. Save dialog, old way (name box + confirm): shows what the program receives.
///                    3. Save dialog, address bar: every combination of "activate the bar" and "press Enter"
///                       on a fresh dialog, with a summary table at the end.
///                    Exit code 0 unless part 1 fails or a dialog hangs (2).
///   --all            Also the old-style dialogs and the folder dialog.
///   --structure      Also prints the structure of each dialog (window classes and numbers).
///   --watch          Describes the window in front five seconds from now. For reporting a program whose
///                    dialog is not recognized: classes and numbers only, no titles and no file names.
///
/// Everything happens in a temporary folder that is removed at the end. Nothing is ever saved: the dialogs
/// only report a choice to this program, which does nothing with it.
/// </summary>
internal static class Program
{
    const uint WM_CLOSE = 0x0010;
    static readonly List<string> Failures = [];
    static readonly List<string> Summary = [];
    static readonly object Gate = new();
    static bool _structure;
    static string _root = "";

    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        UiText.SetLanguage("en");

        if (args.Contains("--watch")) return Watch();
        _structure = args.Contains("--structure");
        bool all = args.Contains("--all");

        Console.WriteLine("FolderLeap dialog check. Windows will open and close by themselves for about three minutes.");
        Console.WriteLine("PLEASE DO NOT TOUCH THE MOUSE OR THE KEYBOARD until the summary appears.");
        Console.WriteLine();

        // Whatever happens, this program ends: a dialog left open on a machine without a user would hang the build.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromMinutes(10));
            Console.WriteLine("TIMEOUT: a dialog did not open or did not close within ten minutes.");
            Environment.Exit(2);
        }) { IsBackground = true };
        watchdog.Start();

        _root = Path.Combine(Path.GetTempPath(), "folderleap-dialogcheck-" + Guid.NewGuid().ToString("N"));
        string start = Path.Combine(_root, "Start");
        string target = Path.Combine(_root, "Target Folder");
        string other = Path.Combine(_root, "Other");
        string sample = Path.Combine(target, "sample file.txt");
        Directory.CreateDirectory(start);
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(other);
        File.WriteAllText(sample, "sample");
        File.WriteAllText(Path.Combine(other, "existing.txt"), "existing");
        var before = Listing(_root);

        try
        {
            CheckOpen("Open dialog (name box, as the application does today)", modern: true, start, target, sample);
            OldWayOnSave(start, other);
            AddressBarBench(start, target, other);
            if (all)
            {
                CheckOpen("old-style Open dialog (name box)", modern: false, start, target, sample);
                OldStyleSave(start, other);
                CheckFolderPicker(start);
            }
            var after = Listing(_root);
            Expect(before.SequenceEqual(after), "nothing was created, changed or removed on disk", "the temporary folder changed");
        }
        finally
        {
            try { Directory.Delete(_root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        Console.WriteLine();
        Console.WriteLine("================ SUMMARY (copy from here) ================");
        foreach (var line in Summary) Console.WriteLine(line);
        foreach (var failure in Failures) Console.WriteLine("FAILED: " + failure);
        Console.WriteLine($"{Failures.Count} failed");
        return Failures.Count == 0 ? 0 : 1;
    }

    // ---- 1. Open dialog, the way in use ------------------------------------------------------------

    static void CheckOpen(string name, bool modern, string start, string target, string sample)
    {
        Section(name);
        using var dialog = new OpenFileDialog
        {
            AutoUpgradeEnabled = modern, InitialDirectory = start, CheckFileExists = true, Multiselect = false, RestoreDirectory = true,
        };
        bool chosen = false;
        string verdict = "not recognized";
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) { Fail(name, "not recognized as a file dialog"); return; }
            if (modern) Expect(found.Kind == DialogKind.Open, $"{name}: recognized as Open", $"was {found.Kind}");
            var channel = found.CreateChannel();
            string? nameBefore = channel.ReadName();

            var navigated = DialogOperator.Run(channel, DialogPlanner.Plan(found.Kind, true, target));
            bool sameName = channel.ReadName() == nameBefore;
            Report(modern, navigated.Succeeded && NativeMethods.IsWindow(window) && sameName,
                $"{name}: Enter on a folder moves there, dialog open, name box as before", $"{navigated.Outcome}, name same: {sameName}");
            verdict = $"recognized {found.Kind}; folder: {navigated.Outcome}";

            if (found.Kind != DialogKind.Open) return;          // only an Open dialog is ever given a file
            var file = DialogOperator.Run(channel, DialogPlanner.Plan(found.Kind, false, sample));
            Expect(file.Outcome == DialogOutcome.FileChosen, $"{name}: Enter on a file chooses it and closes the dialog", file.Outcome.ToString());
            chosen = file.Outcome == DialogOutcome.FileChosen;
            verdict += $"; file: {file.Outcome}";
        });
        if (chosen)
            Expect(result == DialogResult.OK && string.Equals(dialog.FileName, sample, StringComparison.OrdinalIgnoreCase),
                $"{name}: the program received exactly the chosen file", $"{result}, {Relative(dialog.FileName)}");
        Summary.Add($"{name}: {verdict}");
    }

    // ---- 2. Save dialog, the old way: what does the program receive? ---------------------------------

    static void OldWayOnSave(string start, string other)
    {
        const string name = "Save dialog, OLD WAY (folder in the name box + confirm)";
        Section(name);
        using var dialog = NewSaveDialog(true, start, "existing.txt");
        string outcome = "not run";
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) { outcome = "not recognized"; return; }
            var channel = found.CreateChannel();
            Console.WriteLine($"  name box before: [{channel.ReadName()}]");
            outcome = DialogOperator.Run(channel, DialogPlanner.Plan(found.Kind, true, other)).Outcome.ToString();
            Thread.Sleep(1500);
        });
        string line = $"{name}: outcome {outcome}; the program received {result}, file [{Relative(dialog.FileName)}]";
        Console.WriteLine("  " + line);
        Console.WriteLine("  (the start folder was [Start], the folder asked for was [Other], the proposed name [existing.txt])");
        Summary.Add(line);
    }

    // ---- 3. Save dialog through the address bar: every combination ------------------------------------

    sealed record BenchRow(string Strategy, string Case, bool BoxAppeared, bool EnterPressed, string Outcome,
        bool OpenAfter, bool NameSame, bool NoMessage, DialogResult Result, string File, string Notes)
    {
        public bool Good => Outcome == nameof(DialogOutcome.Navigated) && OpenAfter && NameSame && NoMessage && Result == DialogResult.Cancel;
    }

    static void AddressBarBench(string start, string target, string other)
    {
        Section("Save dialog through the ADDRESS BAR: activation x Enter");
        var rows = new List<BenchRow>();
        var good = new List<(AddressActivation, AddressEnter)>();
        foreach (var activation in Enum.GetValues<AddressActivation>())
            foreach (var enter in Enum.GetValues<AddressEnter>())
            {
                // The hard case first: the proposed name exists in the folder asked for, so a save would be noticed.
                var row = BenchRun(activation, enter, "name exists there", () => NewSaveDialog(true, start, "existing.txt"), other);
                rows.Add(row);
                if (row.Good) good.Add((activation, enter));
            }
        foreach (var (activation, enter) in good)
        {
            rows.Add(BenchRun(activation, enter, "new name", () => NewSaveDialog(true, start, "does not exist yet.txt"), target));
            rows.Add(BenchRun(activation, enter, "already there", () => NewSaveDialog(true, other, "existing.txt"), other));
        }
        // What works on Save is worth knowing on the other dialogs too, for one single way of doing things later.
        if (good.Count > 0)
        {
            var (activation, enter) = good[0];
            rows.Add(BenchRun(activation, enter, "OPEN dialog", () => new OpenFileDialog { InitialDirectory = start, RestoreDirectory = true }, target));
            rows.Add(BenchRun(activation, enter, "old-style SAVE", () => NewSaveDialog(false, start, "existing.txt"), other));
        }

        Summary.Add("");
        Summary.Add("Address bar on a Save dialog. GOOD = moved, still open, name unchanged, no message, program got Cancel.");
        Summary.Add("verdict | activation + Enter | case | box | Enter | outcome | open | name same | no msg | program got");
        foreach (var row in rows)
            Summary.Add($"{(row.Good ? "GOOD" : "no  ")} | {row.Strategy} | {row.Case} | {YesNo(row.BoxAppeared)} | {YesNo(row.EnterPressed)} | {row.Outcome} | " +
                        $"{YesNo(row.OpenAfter)} | {YesNo(row.NameSame)} | {YesNo(row.NoMessage)} | {row.Result}{(row.File.Length > 0 ? " [" + row.File + "]" : "")}" +
                        (row.Notes.Length > 0 ? " | " + row.Notes : ""));
        Summary.Add(good.Count == 0
            ? "No combination moved a Save dialog safely."
            : "Combinations that worked: " + string.Join("; ", good.Select(g => $"{g.Item1} + {g.Item2}")));
    }

    static BenchRow BenchRun(AddressActivation activation, AddressEnter enter, string caseName, Func<FileDialog> create, string goTo)
    {
        string strategy = $"{activation} + {enter}";
        Console.WriteLine($"  {strategy}, {caseName}");
        using var dialog = create();
        bool boxAppeared = false, enterPressed = false, openAfter = false, nameSame = false, noMessage = false;
        string outcome = "not run", notes = "";
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) { outcome = "not recognized"; return; }
            var channel = new Win32AddressBarChannel(found, activation, enter);
            var recorder = new Recorder(channel);
            string? nameBefore = channel.ReadName();
            int dialogsBefore = DialogWindowsOfThisProcess().Count;

            outcome = AddressBarOperator.Run(recorder, goTo).Outcome.ToString();
            boxAppeared = recorder.BoxAppeared;
            enterPressed = recorder.EnterPressed;
            notes = string.Join(", ", channel.Notes);
            if (_structure && boxAppeared) Dump(window);

            Thread.Sleep(1500);         // anything the dialog put off has happened by now
            openAfter = NativeMethods.IsWindow(window);
            noMessage = !openAfter || (NativeMethods.IsWindowEnabled(window) && DialogWindowsOfThisProcess().Count <= dialogsBefore);
            nameSame = openAfter && channel.ReadName() == nameBefore;
        });
        string file = result == DialogResult.OK ? Relative(dialog.FileName) : "";
        return new BenchRow(strategy, caseName, boxAppeared, enterPressed, outcome, openAfter, nameSame, noMessage, result, file, notes);
    }

    /// <summary>Notes what the procedure got to, without changing what it does.</summary>
    sealed class Recorder(IAddressBarChannel inner) : IAddressBarChannel
    {
        public bool BoxAppeared, EnterPressed;
        public bool Exists => inner.Exists;
        public bool Enabled => inner.Enabled;
        public string? ReadName() => inner.ReadName();
        public string? ReadAddress() => inner.ReadAddress();
        public bool Activate() => inner.Activate();
        public bool AddressBoxReady() { bool ready = inner.AddressBoxReady(); BoxAppeared |= ready; return ready; }
        public string? ReadAddressBox() => inner.ReadAddressBox();
        public bool WriteAddressBox(string text) => inner.WriteAddressBox(text);
        public bool PressEnterInAddressBox() { bool pressed = inner.PressEnterInAddressBox(); EnterPressed |= pressed; return pressed; }
        public void CancelAddressBox() => inner.CancelAddressBox();
        public void Wait(int milliseconds) => inner.Wait(milliseconds);
    }

    // ---- --all: old-style dialogs and the folder dialog -------------------------------------------------

    static void OldStyleSave(string start, string other)
    {
        const string name = "old-style Save dialog (name box)";
        Section(name);
        using var dialog = NewSaveDialog(false, start, "existing.txt");
        string verdict = "not recognized";
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) return;
            Expect(found.Kind != DialogKind.Open, $"{name}: never recognized as Open", "recognized as Open");
            if (found.Kind is not (DialogKind.Save or DialogKind.UncertainFileDialog)) { verdict = $"recognized {found.Kind}"; return; }
            var channel = found.CreateChannel();
            string? nameBefore = channel.ReadName();
            var outcome = DialogOperator.Run(channel, DialogPlanner.Plan(found.Kind, true, other));
            Thread.Sleep(1500);
            bool open = NativeMethods.IsWindow(window);
            verdict = $"recognized {found.Kind}; folder: {outcome.Outcome}; open: {YesNo(open)}; name same: {YesNo(open && channel.ReadName() == nameBefore)}";
        });
        Summary.Add($"{name}: {verdict}; the program received {result}{(result == DialogResult.OK ? " [" + Relative(dialog.FileName) + "]" : "")}");
    }

    static void CheckFolderPicker(string start)
    {
        Section("folder dialog");
        using var dialog = new FolderBrowserDialog { InitialDirectory = start, ShowNewFolderButton = false };
        string kind = "not a standard dialog";
        RunWithDialog(dialog, window =>
        {
            Thread.Sleep(1500);
            var described = FileDialogs.Describe(window);
            if (described is null) return;
            kind = DialogClassifier.Classify(described.Value.Snapshot).Kind.ToString();
            if (_structure) Dump(window);
        });
        Expect(kind != nameof(DialogKind.Open), "folder dialog: never recognized as Open", "recognized as Open");
        Summary.Add($"folder dialog: recognized as {kind}");
    }

    // ---- plumbing -----------------------------------------------------------------------------------

    static SaveFileDialog NewSaveDialog(bool modern, string initialDirectory, string proposedName) => new()
    {
        AutoUpgradeEnabled = modern, InitialDirectory = initialDirectory, FileName = proposedName, OverwritePrompt = true, RestoreDirectory = true,
    };

    /// <summary>Shows the dialog on this thread and runs <paramref name="script"/> against its window on another.</summary>
    static DialogResult RunWithDialog(CommonDialog dialog, Action<IntPtr> script)
    {
        var known = DialogWindowsOfThisProcess();
        var worker = Task.Run(() =>
        {
            IntPtr window = IntPtr.Zero;
            try
            {
                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (window == IntPtr.Zero && DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(200);
                    window = DialogWindowsOfThisProcess().FirstOrDefault(w => !known.Contains(w));
                }
                if (window == IntPtr.Zero) { Fail("dialog", "no dialog window appeared within 30 s"); return; }
                script(window);
            }
            catch (Exception e)
            {
                Fail("dialog", "exception in the check: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                Close(window);
            }
        });
        DialogResult result = dialog.ShowDialog();
        worker.Wait(TimeSpan.FromSeconds(60));
        return result;
    }

    /// <summary>A dialog builds its content a moment after its window appears: wait until it is recognizable.</summary>
    static DialogTarget? WaitForFileDialog(IntPtr window)
    {
        DialogTarget? found = null;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && NativeMethods.IsWindow(window))
        {
            found = FileDialogs.Inspect(window);
            if (found is not null) break;
            Thread.Sleep(250);
        }
        Thread.Sleep(1000);         // let the first folder finish loading
        found = FileDialogs.Inspect(window) ?? found;
        if (_structure) Dump(window);
        return found;
    }

    static void Dump(IntPtr window)
    {
        var described = FileDialogs.Describe(window);
        if (described is not null) Console.WriteLine("    " + DialogSnapshotText.Describe(described.Value.Snapshot).TrimEnd().Replace("\n", "\n    "));
    }

    static List<IntPtr> DialogWindowsOfThisProcess()
    {
        var windows = new List<IntPtr>();
        uint me = (uint)Environment.ProcessId;
        NativeMethods.EnumWindowsProc collect = (window, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(window, out uint owner);
            if (owner == me && NativeMethods.IsWindowVisible(window) && FileDialogs.Describe(window) is not null) windows.Add(window);
            return true;
        };
        NativeMethods.EnumWindows(collect, IntPtr.Zero);
        GC.KeepAlive(collect);
        return windows;
    }

    static void Close(IntPtr window)
    {
        if (window == IntPtr.Zero) return;
        for (int attempt = 0; attempt < 20 && NativeMethods.IsWindow(window); attempt++)
        {
            // First whatever message box is in the way, then the dialog's own Cancel.
            foreach (var extra in DialogWindowsOfThisProcess())
                if (extra != window) NativeMethods.PostMessage(extra, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            NativeMethods.PostMessage(window, NativeMethods.WM_COMMAND, new IntPtr(NativeMethods.IDCANCEL), IntPtr.Zero);
            Thread.Sleep(300);
            if (attempt > 5 && NativeMethods.IsWindow(window)) NativeMethods.PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    static int Watch()
    {
        Console.WriteLine("Bring the window to examine to the front. Looking in 5 seconds...");
        Thread.Sleep(5000);
        IntPtr window = NativeMethods.GetForegroundWindow();
        var described = FileDialogs.Describe(window);
        if (described is null)
        {
            Console.WriteLine("The window in front is not a standard dialog (class #32770): FolderLeap treats it as a normal window.");
            return 0;
        }
        var kind = DialogClassifier.Classify(described.Value.Snapshot).Kind;
        Console.WriteLine($"FolderLeap sees it as: {kind}");
        Console.WriteLine($"On Enter today: folder -> {DialogPlanner.PlanForUser(kind, true, @"C:\Example\Folder").Action}, " +
                          $"file -> {DialogPlanner.PlanForUser(kind, false, @"C:\Example\Folder\file.txt").Action}");
        Console.WriteLine(DialogSnapshotText.Describe(described.Value.Snapshot));
        return 0;
    }

    static List<string> Listing(string root) =>
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path) + (Directory.Exists(path) ? "\\" : ":" + new FileInfo(path).Length))
            .Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>A path inside the temporary folder, shown without the long random part.</summary>
    static string Relative(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        try
        {
            return path.StartsWith(_root, StringComparison.OrdinalIgnoreCase) ? Path.GetRelativePath(_root, path) : "(outside the test folder) " + Path.GetFileName(path);
        }
        catch (ArgumentException)
        {
            return "(unreadable)";
        }
    }

    static string YesNo(bool value) => value ? "yes" : "NO";

    static void Section(string name) => Console.WriteLine("\n== " + name);

    static void Expect(bool condition, string what, string detail)
    {
        if (condition) Console.WriteLine("  PASS  " + what);
        else Fail(what, detail);
    }

    /// <summary>Modern dialogs must work; old-style ones are best effort and are only reported.</summary>
    static void Report(bool required, bool condition, string what, string detail)
    {
        if (condition) Console.WriteLine("  PASS  " + what);
        else if (required) Fail(what, detail);
        else Console.WriteLine($"  note  {what}: {detail}");
    }

    static void Fail(string what, string detail)
    {
        Console.WriteLine($"  FAIL  {what}: {detail}");
        lock (Gate) Failures.Add($"{what}: {detail}");
    }
}
