using FolderLeap.App;
using FolderLeap.Core;

namespace FolderLeap.DialogCheck;

/// <summary>
/// Checks the file dialog code against real Windows dialogs.
///
///   (no arguments)   Opens Open, Save and folder dialogs by itself, drives them, and verifies: the folder
///                    changes, the proposed file name is preserved, a file is chosen only in an Open dialog,
///                    nothing is written to disk. Exit code 0 = all good, 1 = something failed, 2 = timed out.
///   --watch          Describes whatever window is in front five seconds from now, and how FolderLeap would
///                    treat it. For reporting a program whose dialog is not recognized: it prints window
///                    classes and numbers only, no titles and no file names.
/// </summary>
internal static class Program
{
    const uint WM_CLOSE = 0x0010;
    static readonly List<string> Failures = [];
    static readonly List<string> Warnings = [];
    static readonly object Gate = new();

    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        UiText.SetLanguage("en");

        if (args.Length > 0 && args[0] == "--watch") return Watch();

        // Whatever happens, this program ends: a dialog left open on a machine without a user would hang the build.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromMinutes(3));
            Console.WriteLine("TIMEOUT: a dialog did not open or did not close within three minutes.");
            Environment.Exit(2);
        }) { IsBackground = true };
        watchdog.Start();

        string root = Path.Combine(Path.GetTempPath(), "folderleap-dialogcheck-" + Guid.NewGuid().ToString("N"));
        string start = Path.Combine(root, "Start");
        string target = Path.Combine(root, "Target Folder");
        string other = Path.Combine(root, "Other");
        string sample = Path.Combine(target, "sample file.txt");
        string existing = Path.Combine(other, "existing.txt");
        Directory.CreateDirectory(start);
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(other);
        File.WriteAllText(sample, "sample");
        File.WriteAllText(existing, "existing");
        var before = Listing(root);

        try
        {
            CheckOpen("modern Open dialog", modern: true, start, target, sample);
            CheckSave("modern Save dialog", modern: true, start, target, other, existing);
            // The dangerous cases: a confirm issued by FolderLeap must never meet a real file name.
            CheckSaveNeverConfirms("modern Save, already in the wanted folder, new name", true, initial: target, proposed: "does not exist yet.txt", goTo: target);
            CheckSaveNeverConfirms("modern Save, already in the wanted folder, existing name", true, initial: other, proposed: "existing.txt", goTo: other);
            CheckSaveNeverConfirms("modern Save, moving to a folder where the proposed name exists", true, initial: start, proposed: "existing.txt", goTo: other);
            CheckSaveNeverConfirms("modern Save, moving to a folder where the proposed name is new", true, initial: start, proposed: "does not exist yet.txt", goTo: target);
            CheckSaveNeverConfirms("old-style Save, moving to a folder where the proposed name exists", false, initial: start, proposed: "existing.txt", goTo: other);
            CheckOpen("old-style Open dialog", modern: false, start, target, sample);
            CheckSave("old-style Save dialog", modern: false, start, target, other, existing);
            CheckFolderPicker(start);

            var after = Listing(root);
            Expect(before.SequenceEqual(after), "nothing was created, changed or removed on disk",
                "before: " + string.Join(" | ", before) + "\n      after:  " + string.Join(" | ", after));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        Console.WriteLine();
        foreach (var warning in Warnings) Console.WriteLine("WARNING: " + warning);
        foreach (var failure in Failures) Console.WriteLine("FAILED: " + failure);
        Console.WriteLine($"{Failures.Count} failed, {Warnings.Count} warnings");
        return Failures.Count == 0 ? 0 : 1;
    }

    // ---- the cases ------------------------------------------------------------------------------

    static void CheckOpen(string name, bool modern, string start, string target, string sample)
    {
        Section(name);
        using var dialog = new OpenFileDialog
        {
            AutoUpgradeEnabled = modern,
            InitialDirectory = start,
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true,
        };
        bool closedByChoice = false;
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) { Fail(name, "the window was not recognized as a file dialog"); return; }
            Console.WriteLine($"  recognized as: {found.Kind}");

            if (modern) Expect(found.Kind == DialogKind.Open, $"{name}: recognized as Open", $"was {found.Kind}");
            else
            {
                // Old-style dialogs cannot be told apart: the cautious answer is "uncertain".
                if (found.Kind != DialogKind.UncertainFileDialog) Warn($"{name}: recognized as {found.Kind}, expected UncertainFileDialog");
            }

            var channel = found.CreateChannel();
            string? nameBefore = channel.ReadName();
            Expect(nameBefore is not null, $"{name}: the file name box can be read", "ReadName returned null");

            var navigate = DialogPlanner.Plan(found.Kind, true, target);
            var navigated = DialogOperator.Run(channel, navigate);
            Console.WriteLine($"  navigate to a folder: {navigated.Outcome}; address bar: [{channel.ReadAddress()}]");
            Report(modern, navigated.Succeeded, $"{name}: Enter on a folder moves the dialog there", navigated.Outcome.ToString());
            if (modern && navigated.Outcome == DialogOutcome.NavigatedUnverified) Warn($"{name}: the folder could not be confirmed on the address bar");
            Expect(NativeMethods.IsWindow(window), $"{name}: the dialog is still open after navigating", "it closed");
            if (navigated.Succeeded) Expect(channel.ReadName() == nameBefore, $"{name}: the name box is as it was", $"now [{channel.ReadName()}]");

            if (found.Kind != DialogKind.Open) return;          // only an Open dialog is ever given a file
            var choose = DialogPlanner.Plan(found.Kind, false, sample);
            var chosen = DialogOperator.Run(channel, choose);
            Console.WriteLine($"  choose a file: {chosen.Outcome}");
            Expect(chosen.Outcome == DialogOutcome.FileChosen, $"{name}: Enter on a file chooses it and closes the dialog", chosen.Outcome.ToString());
            closedByChoice = chosen.Outcome == DialogOutcome.FileChosen;
        });

        if (closedByChoice)
        {
            Expect(result == DialogResult.OK, $"{name}: the program received 'OK'", result.ToString());
            Expect(string.Equals(dialog.FileName, sample, StringComparison.OrdinalIgnoreCase),
                $"{name}: the program received exactly the chosen file", $"received a different path ({Path.GetFileName(dialog.FileName)})");
        }
    }

    static void CheckSave(string name, bool modern, string start, string target, string other, string existing)
    {
        Section(name);
        const string proposed = "Proposed name.txt";
        const string edited = "Edited by the user.txt";
        using var dialog = new SaveFileDialog
        {
            AutoUpgradeEnabled = modern,
            InitialDirectory = start,
            FileName = proposed,
            OverwritePrompt = true,
            RestoreDirectory = true,
        };
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) { Fail(name, "the window was not recognized as a file dialog"); return; }
            Console.WriteLine($"  recognized as: {found.Kind}");

            // The one mistake that must never happen: taking a Save dialog for an Open dialog.
            Expect(found.Kind != DialogKind.Open, $"{name}: never recognized as Open", "recognized as Open");
            if (modern) Expect(found.Kind == DialogKind.Save, $"{name}: recognized as Save", $"was {found.Kind}");
            else if (found.Kind != DialogKind.UncertainFileDialog) Warn($"{name}: recognized as {found.Kind}, expected UncertainFileDialog");
            if (found.Kind is not (DialogKind.Save or DialogKind.UncertainFileDialog)) return;

            var channel = found.CreateChannel();
            Expect(channel.ReadName() == proposed, $"{name}: the proposed name can be read", $"read [{channel.ReadName()}]");

            var toFolder = DialogPlanner.Plan(found.Kind, true, target);
            var first = DialogOperator.Run(channel, toFolder);
            Console.WriteLine($"  navigate to a folder: {first.Outcome}; address bar: [{channel.ReadAddress()}]");
            Report(modern, first.Succeeded, $"{name}: Enter on a folder moves the dialog there", first.Outcome.ToString());
            Expect(NativeMethods.IsWindow(window), $"{name}: the dialog is still open (nothing was saved)", "it closed");
            Expect(channel.ReadName() == proposed, $"{name}: the proposed name is unchanged after navigating", $"now [{channel.ReadName()}]");

            // Enter on an existing file: only its folder is used, its name is never written.
            var toFile = DialogPlanner.Plan(found.Kind, false, existing);
            Expect(toFile.Action == EnterAction.NavigateDialog && toFile.Text is not null && !toFile.Text.Contains("existing.txt"),
                $"{name}: the plan for a file contains its folder only", $"plan text [{toFile.Text}]");
            var second = DialogOperator.Run(channel, toFile);
            Console.WriteLine($"  navigate to the folder of a file: {second.Outcome}; address bar: [{channel.ReadAddress()}]");
            Report(modern, second.Succeeded, $"{name}: Enter on a file moves to its folder", second.Outcome.ToString());
            Expect(NativeMethods.IsWindow(window), $"{name}: the dialog is still open after Enter on a file", "it closed");
            Expect(channel.ReadName() == proposed, $"{name}: the proposed name is unchanged after Enter on a file", $"now [{channel.ReadName()}]");

            // A name typed by the user is preserved just the same.
            if (channel.WriteName(edited))
            {
                var third = DialogOperator.Run(channel, toFolder);
                Console.WriteLine($"  navigate with an edited name: {third.Outcome}");
                Expect(channel.ReadName() == edited, $"{name}: a name edited by the user is unchanged after navigating", $"now [{channel.ReadName()}]");
            }
            else Warn($"{name}: could not type a name to test with");
        });
        Expect(result == DialogResult.Cancel, $"{name}: the dialog ended by Cancel, nothing was saved", result.ToString());
    }

    /// <summary>
    /// Enter on a folder in a Save dialog whose name box holds a name that would save, or ask to overwrite,
    /// if the dialog ever acted on it. Afterwards, and again a little later: the dialog is still open, it is
    /// not showing any message, the name is untouched, and the program got "Cancel".
    /// </summary>
    static void CheckSaveNeverConfirms(string name, bool modern, string initial, string proposed, string goTo)
    {
        Section(name);
        using var dialog = new SaveFileDialog
        {
            AutoUpgradeEnabled = modern,
            InitialDirectory = initial,
            FileName = proposed,
            OverwritePrompt = true,
            RestoreDirectory = true,
        };
        var result = RunWithDialog(dialog, window =>
        {
            var found = WaitForFileDialog(window);
            if (found is null) { Fail(name, "the window was not recognized as a file dialog"); return; }
            Expect(found.Kind != DialogKind.Open, $"{name}: never recognized as Open", "recognized as Open");
            if (found.Kind is not (DialogKind.Save or DialogKind.UncertainFileDialog)) return;

            var channel = found.CreateChannel();
            Console.WriteLine($"  address bar before: [{channel.ReadAddress()}]");
            var others = DialogWindowsOfThisProcess();
            var outcome = DialogOperator.Run(channel, DialogPlanner.Plan(found.Kind, true, goTo));
            Console.WriteLine($"  outcome: {outcome.Outcome}; address bar after: [{channel.ReadAddress()}]");
            Report(modern, outcome.Succeeded, $"{name}: the dialog is in the wanted folder", outcome.Outcome.ToString());

            // Twice: at once, and after the dialog has had time to do anything it may have put off.
            foreach (int pause in new[] { 0, 2500 })
            {
                Thread.Sleep(pause);
                string when = pause == 0 ? "at once" : "2.5 s later";
                Expect(NativeMethods.IsWindow(window), $"{name}: the dialog is still open ({when})", "it closed: a save was confirmed");
                Expect(NativeMethods.IsWindowEnabled(window), $"{name}: no overwrite question or other message ({when})", "the dialog is showing a message");
                Expect(DialogWindowsOfThisProcess().Count <= others.Count, $"{name}: no extra dialog appeared ({when})", "another dialog window is open");
                if (outcome.Outcome != DialogOutcome.NoAnswer)
                    Expect(channel.ReadName() == proposed, $"{name}: the proposed name is untouched ({when})", $"now [{channel.ReadName()}]");
            }
        });
        Expect(result == DialogResult.Cancel, $"{name}: the program got 'Cancel': nothing was saved", result.ToString());
    }

    static void CheckFolderPicker(string start)
    {
        Section("folder dialog");
        using var dialog = new FolderBrowserDialog { InitialDirectory = start, ShowNewFolderButton = false };
        RunWithDialog(dialog, window =>
        {
            Thread.Sleep(1500);
            var described = FileDialogs.Describe(window);
            if (described is null) { Console.WriteLine("  not a #32770 window: FolderLeap ignores it."); return; }
            var info = DialogClassifier.Classify(described.Value.Snapshot);
            Console.WriteLine($"  recognized as: {info.Kind}");
            Console.WriteLine(Indent(DialogSnapshotText.Describe(described.Value.Snapshot)));
            Expect(info.Kind != DialogKind.Open, "folder dialog: never recognized as Open", "recognized as Open");
            if (info.Kind is not (DialogKind.FolderPicker or DialogKind.None))
                Warn($"folder dialog: recognized as {info.Kind}; FolderLeap would type a folder path into it");
        });
    }

    // ---- plumbing -------------------------------------------------------------------------------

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
                Fail("dialog", "exception in the check: " + e);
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
        var described = FileDialogs.Describe(window);
        if (described is not null) Console.WriteLine(Indent(DialogSnapshotText.Describe(described.Value.Snapshot)));
        return found;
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
            // First the dialog's own Cancel; if a message box is in the way, close whatever is there.
            NativeMethods.PostMessage(window, NativeMethods.WM_COMMAND, new IntPtr(NativeMethods.IDCANCEL), IntPtr.Zero);
            Thread.Sleep(300);
            if (!NativeMethods.IsWindow(window)) return;
            foreach (var extra in DialogWindowsOfThisProcess())
                if (extra != window) NativeMethods.PostMessage(extra, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            if (attempt > 5) NativeMethods.PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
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
        var info = DialogClassifier.Classify(described.Value.Snapshot);
        Console.WriteLine($"FolderLeap sees it as: {info.Kind}");
        Console.WriteLine($"On Enter: folder -> {DialogPlanner.Plan(info.Kind, true, @"C:\Example\Folder").Action}, " +
                          $"file -> {DialogPlanner.Plan(info.Kind, false, @"C:\Example\Folder\file.txt").Action}");
        Console.WriteLine(DialogSnapshotText.Describe(described.Value.Snapshot));
        return 0;
    }

    static List<string> Listing(string root) =>
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path) + (Directory.Exists(path) ? "\\" : ":" + new FileInfo(path).Length))
            .Order(StringComparer.OrdinalIgnoreCase).ToList();

    static string Indent(string text) => "    " + text.TrimEnd().Replace("\n", "\n    ");

    static void Section(string name) => Console.WriteLine("\n== " + name);

    static void Expect(bool condition, string what, string detail)
    {
        if (condition) Console.WriteLine("  PASS  " + what);
        else Fail(what, detail);
    }

    /// <summary>Modern dialogs must work; old-style ones are best effort and only produce a warning.</summary>
    static void Report(bool required, bool condition, string what, string detail)
    {
        if (condition) Console.WriteLine("  PASS  " + what);
        else if (required) Fail(what, detail);
        else Warn(what + ": " + detail);
    }

    static void Fail(string what, string detail)
    {
        Console.WriteLine($"  FAIL  {what}: {detail}");
        lock (Gate) Failures.Add($"{what}: {detail}");
    }

    static void Warn(string text)
    {
        Console.WriteLine("  WARN  " + text);
        lock (Gate) Warnings.Add(text);
    }
}
