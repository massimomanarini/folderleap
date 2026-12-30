using FolderLeap.App;
using FolderLeap.Core;

namespace FolderLeap.DialogCheck;

/// <summary>
/// Checks the file dialog code on real Windows dialogs, which is the only place where it can be checked.
///
///   (no arguments)   The regular check, about a minute:
///                    - Open dialog: name box and confirm, as the application does (must pass);
///                    - Save dialog: address bar, as the application does (must pass), in several situations;
///                    - old-style Save dialog: must be left alone;
///                    - folder dialog through the address bar: an experiment, reported but never a failure.
///                    Exit code 0 = all good, 1 = something failed, 2 = a dialog hung.
///   --bench          Also the experiment of 30 December 2026: every combination of "activate the address
///                    bar" and "press Enter" on a Save dialog. Three minutes more; some of them type real
///                    keys, so the dialogs must stay in front.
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
        bool bench = args.Contains("--bench");

        Console.WriteLine($"FolderLeap dialog check. Windows will open and close by themselves for about {(bench ? "four minutes" : "one minute")}.");
        Console.WriteLine("PLEASE DO NOT TOUCH THE MOUSE OR THE KEYBOARD until the summary appears.");
        Console.WriteLine();

        // Whatever happens, this program ends: a dialog left open on a machine without a user would hang the build.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromMinutes(12));
            Console.WriteLine("TIMEOUT: a dialog did not open or did not close within twelve minutes.");
            Environment.Exit(2);
        }) { IsBackground = true };
        watchdog.Start();

        _root = Path.Combine(Path.GetTempPath(), "folderleap-dialogcheck-" + Guid.NewGuid().ToString("N"));
        string start = Path.Combine(_root, "Start");
        string target = Path.Combine(_root, "Target Folder");
        string other = Path.Combine(_root, "Other");
        string sample = Path.Combine(target, "sample file.txt");
        string missing = Path.Combine(_root, "This folder does not exist");
        Directory.CreateDirectory(start);
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(other);
        File.WriteAllText(sample, "sample");
        File.WriteAllText(Path.Combine(other, "existing.txt"), "existing");
        string awkward = CreateAwkwardFolder(_root);
        var before = Listing(_root);

        try
        {
            CheckOpen("Open dialog (name box and confirm)", modern: true, start, target, sample);

            Section("Save dialog (address bar)");
            SaveCase("proposed name exists in the folder asked for", start, "existing.txt", other);
            SaveCase("proposed name is new", start, "does not exist yet.txt", target);
            SaveCase("already in the folder asked for", other, "existing.txt", other);
            SaveCase("name edited by the user before moving", start, "existing.txt", other, editedName: "Edited by the user.txt");
            SaveCase($"folder with accents and spaces, path of {awkward.Length} characters", start, "existing.txt", awkward);
            SaveCase("folder that does not exist: must fail without harm", start, "existing.txt", missing, mustMove: false);

            OldStyleSaveIsLeftAlone(start, other);
            FolderPickerExperiment(start, target);

            if (bench)
            {
                // The old way on a Save dialog (folder in the name box, then confirm) is not here any more: on
                // 30 December 2026 it made the dialog save "Start\existing.txt", and the code now refuses to do it.
                AddressBarBench(start, target, other);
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

    /// <summary>
    /// A folder whose name has accents and spaces, nested until its full path is close to the longest
    /// path a dialog accepts.
    /// </summary>
    static string CreateAwkwardFolder(string root)
    {
        string path = Path.Combine(root, "Società Caffè Brusà (2024)");
        while (path.Length + 31 <= DialogPlanner.MaxDialogPathLength - 8)
            path = Path.Combine(path, "cartella con spazi è à ü " + (path.Length % 97).ToString("00"));
        Directory.CreateDirectory(path);
        return path;
    }

    // ---- Save dialog, the way in use: the address bar ---------------------------------------------------

    /// <summary>
    /// One Save dialog moved the way the application moves it. What must hold in every case: the dialog is
    /// still open afterwards, shows no message left behind, the name box is as it was, and the program
    /// receives "Cancel" (nothing was saved). With <paramref name="mustMove"/>, also that it got there.
    /// </summary>
    static void SaveCase(string what, string initial, string proposed, string goTo, string? editedName = null, bool mustMove = true)
    {
        string name = "Save: " + what;
        Console.WriteLine("  " + name);
        using var dialog = NewSaveDialog(true, initial, proposed);
        string outcome = "not run";
        bool open = false, nameSame = false, noMessage = false, recognized = false;
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null || found.Kind != DialogKind.Save) { outcome = $"recognized as {found?.Kind.ToString() ?? "nothing"}"; return; }
            recognized = true;
            // A user typing a name is imitated by writing the box; what counts is that it is the same afterwards.
            if (editedName is not null && !WindowText.Write(found.NameBox, editedName)) { outcome = "could not type the edited name"; return; }

            var plan = DialogPlanner.Plan(found.Kind, true, goTo);
            if (plan.Action != EnterAction.NavigateByAddressBar) { outcome = $"plan was {plan.Action}"; return; }
            var channel = new Win32AddressBarChannel(found);
            string? nameBefore = channel.ReadName();
            int dialogsBefore = DialogWindowsOfThisProcess().Count;

            outcome = AddressBarOperator.Run(channel, plan).Outcome.ToString();
            Thread.Sleep(1200);         // anything the dialog put off has happened by now
            open = NativeMethods.IsWindow(window);
            noMessage = mustMove
                ? open && NativeMethods.IsWindowEnabled(window) && DialogWindowsOfThisProcess().Count <= dialogsBefore
                : true;                 // a dialog asked for a missing folder may well answer with a message of its own
            nameSame = open && channel.ReadName() == nameBefore;
        });
        bool moved = outcome == nameof(DialogOutcome.Navigated);
        bool good = recognized && open && nameSame && noMessage && result == DialogResult.Cancel && (mustMove ? moved : !moved);
        string line = $"{(good ? "ok  " : "FAIL")} | {name} | {outcome} | open {YesNo(open)} | name same {YesNo(nameSame)} | no message {YesNo(noMessage)} | " +
                      $"program got {result}{(result == DialogResult.OK ? " [" + Relative(dialog.FileName) + "]" : "")}";
        Summary.Add(line);
        if (!good) lock (Gate) Failures.Add(line);
    }

    static void OldStyleSaveIsLeftAlone(string start, string other)
    {
        const string name = "old-style Save dialog";
        Section(name);
        using var dialog = NewSaveDialog(false, start, "existing.txt");
        string kind = "not recognized", action = "";
        bool open = false, nameSame = false;
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) return;
            kind = found.Kind.ToString();
            string? nameBefore = WindowText.Read(found.NameBox);
            action = DialogPlanner.Plan(found.Kind, true, other).Action.ToString();     // what the application would do: nothing to the dialog
            Thread.Sleep(500);
            open = NativeMethods.IsWindow(window);
            nameSame = open && WindowText.Read(found.NameBox) == nameBefore;
        });
        bool good = kind != nameof(DialogKind.Open) && kind != nameof(DialogKind.Save) && (action.Length == 0 || action == nameof(EnterAction.CopyPath))
                    && result == DialogResult.Cancel;
        string line = $"{(good ? "ok  " : "FAIL")} | {name}: recognized as {kind}; on Enter: {(action.Length == 0 ? "nothing" : action)}; open {YesNo(open)}; name same {YesNo(nameSame)}; program got {result}";
        Summary.Add(line);
        if (!good) lock (Gate) Failures.Add(line);
    }

    /// <summary>Not what the application does today (it copies the path): would the address bar work here too?</summary>
    static void FolderPickerExperiment(string start, string target)
    {
        Section("folder dialog (experiment)");
        using var dialog = new FolderBrowserDialog { InitialDirectory = start, ShowNewFolderButton = false };
        string kind = "not a standard dialog", outcome = "not run";
        bool open = false;
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) return;
            kind = found.Kind.ToString();
            outcome = AddressBarOperator.Run(new Win32AddressBarChannel(found), target).Outcome.ToString();
            Thread.Sleep(1200);
            open = NativeMethods.IsWindow(window);
        });
        Expect(kind != nameof(DialogKind.Open) && kind != nameof(DialogKind.Save), "folder dialog: not taken for an Open or Save dialog", kind);
        Summary.Add($"info | folder dialog, recognized as {kind}; EXPERIMENT through the address bar: {outcome}; open {YesNo(open)}; program got {result}" +
                    (result == DialogResult.OK ? " [" + Relative(dialog.SelectedPath) + "]" : ""));
    }

    // ---- Open dialog, the way in use: name box and confirm ----------------------------------------------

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
        Summary.Add($"{(Failures.Any(f => f.StartsWith(name, StringComparison.Ordinal)) ? "FAIL" : "ok  ")} | {name}: {verdict}");
    }

    // ---- --bench: Save dialog through the address bar, every combination ----------------------------------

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
            var channel = new BenchAddressBarChannel(found, activation, enter);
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
        Console.WriteLine($"On Enter: folder -> {DialogPlanner.Plan(kind, true, @"C:\Example\Folder").Action}, " +
                          $"file -> {DialogPlanner.Plan(kind, false, @"C:\Example\Folder\file.txt").Action}");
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
