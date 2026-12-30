namespace FolderLeap.Core.Tests;

public static class DialogTests
{
    // ---- structures, written the way a window spy shows them: "Class#id" with the ancestors nearest first ----

    static DialogControl C(string classAndId, params string[] ancestors) => C(classAndId, true, ancestors);

    static DialogControl C(string classAndId, bool visible, params string[] ancestors)
    {
        var parts = classAndId.Split('#');
        return new DialogControl(parts[0], parts.Length > 1 ? int.Parse(parts[1]) : 0, visible, ancestors);
    }

    static readonly DialogControl[] CommonModernParts =
    [
        C("WorkerW"), C("ReBarWindow32", "WorkerW"), C("Address Band Root", "ReBarWindow32", "WorkerW"),
        C("msctls_progress32", "Address Band Root", "ReBarWindow32", "WorkerW"),
        C("Breadcrumb Parent", "msctls_progress32", "Address Band Root", "ReBarWindow32", "WorkerW"),
        C("ToolbarWindow32#1001", "Breadcrumb Parent", "msctls_progress32", "Address Band Root", "ReBarWindow32", "WorkerW"),
        C("Edit#41477", false, "ComboBox", "ComboBoxEx32", "Address Band Root", "ReBarWindow32", "WorkerW"),
        C("UniversalSearchBand", "ReBarWindow32", "WorkerW"),
        C("Edit", "Search Box", "UniversalSearchBand", "ReBarWindow32", "WorkerW"),
        C("DUIViewWndClassName"), C("DirectUIHWND", "DUIViewWndClassName"),
        C("SHELLDLL_DefView", "CtrlNotifySink", "DirectUIHWND", "DUIViewWndClassName"),
        C("Button#2"),
    ];

    static DialogSnapshot ModernOpen() => new("#32770",
    [
        .. CommonModernParts,
        C("ComboBoxEx32#1148"), C("ComboBox#1148", "ComboBoxEx32"), C("Edit#1148", "ComboBox", "ComboBoxEx32"),
        C("ComboBox#1136"), C("Button#1"),
    ]);

    static DialogSnapshot ModernSave() => new("#32770",
    [
        .. CommonModernParts,
        C("FloatNotifySink", "DirectUIHWND", "DUIViewWndClassName"),
        C("ComboBox", "FloatNotifySink", "DirectUIHWND", "DUIViewWndClassName"),
        C("Edit#1001", "ComboBox", "FloatNotifySink", "DirectUIHWND", "DUIViewWndClassName"),
        C("FloatNotifySink", "DirectUIHWND", "DUIViewWndClassName"),
        C("ComboBox", "FloatNotifySink", "DirectUIHWND", "DUIViewWndClassName"),
        C("Button#1"),
    ]);

    static DialogSnapshot ModernFolderPicker() => new("#32770", [.. CommonModernParts, C("Edit#1152"), C("Button#1")]);

    static DialogSnapshot LegacyDialog() => new("#32770",
    [
        C("Static#1091"), C("ComboBox#1137"), C("ToolbarWindow32#1184"), C("SHELLDLL_DefView#1121"),
        C("ComboBoxEx32#1148"), C("ComboBox#1148", "ComboBoxEx32"), C("Edit#1148", "ComboBox", "ComboBoxEx32"),
        C("ComboBox#1136"), C("Button#1"), C("Button#2"),
    ]);

    static DialogSnapshot VeryOldDialog() => new("#32770",
        [C("Edit#1152"), C("ListBox#1120"), C("ListBox#1121"), C("ComboBox#1136"), C("Button#1"), C("Button#2")]);

    static DialogSnapshot MessageBox() => new("#32770", [C("Static#65535"), C("Button#1"), C("Button#2")]);

    static DialogSnapshot OrdinaryDialogWithTextBox() => new("#32770", [C("Static"), C("Edit#1152"), C("Edit#100"), C("Button#1")]);

    /// <summary>A dialog that behaves like the real ones, as far as the procedure can tell.</summary>
    sealed class FakeDialog : IDialogChannel
    {
        public string Name = "";
        public string Address = @"Address: C:\Start";
        public bool HasAddress = true, Reachable = true, WritesAccepted = true, ConfirmWorks = true;
        public bool IsSave, ClosesOnConfirm, ShowsMessageOnConfirm, KeepsTypedText, NeverNavigates, FightsRestoreOnce, FightsRestoreAlways;
        public readonly List<string> Written = [];
        public readonly List<string> ConfirmedWith = [];
        public int WaitedMilliseconds;
        string _nameBeforeTyping = "";
        bool _fought;

        public bool Exists { get; set; } = true;

        public bool Enabled { get; set; } = true;

        public string? ReadName() => Reachable && Exists ? Name : null;

        public bool WriteName(string text)
        {
            if (!Reachable || !Exists || !WritesAccepted) return false;
            Written.Add(text);
            if (FightsRestoreAlways && ConfirmedWith.Count > 0) return true;      // pretends, but keeps its own text
            Name = text;
            return true;
        }

        public string? ReadAddress() => HasAddress && Reachable && Exists ? Address : null;

        public bool Confirm()
        {
            if (!Reachable || !Exists || !ConfirmWorks) return false;
            ConfirmedWith.Add(Name);
            if (ShowsMessageOnConfirm) { Enabled = false; return true; }
            if (ClosesOnConfirm) { Exists = false; return true; }
            if (NeverNavigates) return true;
            if (Name.EndsWith('\\'))
            {
                Address = "Address: " + Name.TrimEnd('\\');
                // Real dialogs differ here: some clear the box, some put the old name back, some leave the path.
                if (!KeepsTypedText) Name = IsSave ? "" : "";
            }
            else if (!IsSave)
            {
                Exists = false;         // an Open dialog given a file returns it
            }
            return true;
        }

        public void Wait(int milliseconds)
        {
            WaitedMilliseconds += milliseconds;
            if (FightsRestoreOnce && !_fought && ConfirmedWith.Count > 0 && Written.Count >= 2)
            {
                _fought = true;
                Name = "";              // the dialog rewrites the box a moment after the folder has loaded
            }
        }

        public FakeDialog WithName(string name)
        {
            Name = name;
            _nameBeforeTyping = name;
            return this;
        }

        public string OriginalName => _nameBeforeTyping;
    }

    /// <summary>A dialog whose address bar always shows a name instead of the path.</summary>
    sealed class NamedPlace(FakeDialog inner) : IDialogChannel
    {
        public bool Exists => inner.Exists;
        public bool Enabled => inner.Enabled;
        public string? ReadName() => inner.ReadName();
        public bool WriteName(string text) => inner.WriteName(text);
        public string? ReadAddress() => "Address: Documents";
        public bool Confirm() => inner.Confirm();
        public void Wait(int milliseconds) => inner.Wait(milliseconds);
    }

    static DialogPlan Navigate(string folder) => DialogPlanner.Plan(DialogKind.Save, true, folder);

    public static void Register(TestRunner runner)
    {
        runner.Group("File dialogs: recognizing them");

        runner.Test("modern Open, Save and folder dialogs are told apart by structure", () =>
        {
            var open = DialogClassifier.Classify(ModernOpen());
            Check.Equal(DialogKind.Open, open.Kind);
            Check.Equal("Edit", ModernOpen().Controls[open.FileNameControl].ClassName);
            Check.Equal(1148, ModernOpen().Controls[open.FileNameControl].Id, "the name box, not the address or search box");
            Check.Equal(1, ModernOpen().Controls[open.ConfirmButton].Id);
            Check.Equal("ToolbarWindow32", ModernOpen().Controls[open.AddressControl].ClassName);

            var save = DialogClassifier.Classify(ModernSave());
            Check.Equal(DialogKind.Save, save.Kind);
            Check.Equal(1001, ModernSave().Controls[save.FileNameControl].Id);
            Check.True(save.ConfirmButton >= 0 && save.AddressControl >= 0, "button and address found");

            Check.Equal(DialogKind.FolderPicker, DialogClassifier.Classify(ModernFolderPicker()).Kind);
        });

        runner.Test("older dialogs cannot be told apart and are treated as uncertain", () =>
        {
            var legacy = DialogClassifier.Classify(LegacyDialog());
            Check.Equal(DialogKind.UncertainFileDialog, legacy.Kind);
            Check.Equal(1148, LegacyDialog().Controls[legacy.FileNameControl].Id);
            Check.Equal(-1, legacy.AddressControl, "no address bar to check against");
            var veryOld = DialogClassifier.Classify(VeryOldDialog());
            Check.Equal(DialogKind.UncertainFileDialog, veryOld.Kind);
            Check.Equal(1152, VeryOldDialog().Controls[veryOld.FileNameControl].Id);
        });

        runner.Test("other windows are left alone", () =>
        {
            Check.Equal(DialogKind.None, DialogClassifier.Classify(MessageBox()).Kind, "message box");
            Check.Equal(DialogKind.None, DialogClassifier.Classify(OrdinaryDialogWithTextBox()).Kind, "a dialog with a text box is not a file dialog");
            Check.Equal(DialogKind.None, DialogClassifier.Classify(new DialogSnapshot("Notepad", ModernOpen().Controls)).Kind, "not a dialog window");
            Check.Equal(DialogKind.None, DialogClassifier.Classify(new DialogSnapshot("#32770", [])).Kind, "empty dialog");
            Check.Equal(DialogKind.None, DialogClassifier.Classify(new DialogSnapshot("#32770", [.. CommonModernParts])).Kind, "no name box at all");
            Check.True(!DialogInfo.NotADialog.IsFileDialog, "not a file dialog");
        });

        runner.Test("doubt never becomes 'Open'", () =>
        {
            // Both kinds of name box at once: unknown layout.
            var both = new DialogSnapshot("#32770", [.. ModernSave().Controls, C("ComboBoxEx32#1148"), C("Edit#1148", "ComboBox", "ComboBoxEx32")]);
            Check.Equal(DialogKind.UncertainFileDialog, DialogClassifier.Classify(both).Kind);

            // An Open-looking name box that is hidden does not count.
            var hidden = new DialogSnapshot("#32770", [.. CommonModernParts, C("Edit#1148", false, "ComboBox", "ComboBoxEx32"), C("Button#1")]);
            Check.Equal(DialogKind.None, DialogClassifier.Classify(hidden).Kind);

            // Class names are compared without regard to case.
            var lower = new DialogSnapshot("#32770", ModernSave().Controls
                .Select(c => c with { ClassName = c.ClassName.ToLowerInvariant(), AncestorClasses = c.AncestorClasses.Select(a => a.ToLowerInvariant()).ToList() }).ToList());
            Check.Equal(DialogKind.Save, DialogClassifier.Classify(lower).Kind);
        });

        runner.Group("File dialogs: what Enter does");

        runner.Test("the rules of section 6.3", () =>
        {
            const string folder = @"C:\Archivio\Rossi\Contratti", file = @"C:\Archivio\Rossi\Contratti\Contratto.pdf";
            Check.Equal(new DialogPlan(EnterAction.OpenNormally, null, null), DialogPlanner.Plan(DialogKind.None, true, folder));
            Check.Equal(new DialogPlan(EnterAction.NavigateDialog, folder + @"\", folder), DialogPlanner.Plan(DialogKind.Open, true, folder));
            Check.Equal(new DialogPlan(EnterAction.ChooseFileInDialog, file, folder), DialogPlanner.Plan(DialogKind.Open, false, file));
            foreach (var kind in new[] { DialogKind.Save, DialogKind.UncertainFileDialog })
            {
                Check.Equal(new DialogPlan(EnterAction.NavigateDialog, folder + @"\", folder), DialogPlanner.Plan(kind, true, folder), $"{kind}, folder");
                Check.Equal(new DialogPlan(EnterAction.NavigateDialog, folder + @"\", folder), DialogPlanner.Plan(kind, false, file), $"{kind}, file: its folder only");
            }
            Check.Equal(new DialogPlan(EnterAction.CopyPath, null, folder), DialogPlanner.Plan(DialogKind.FolderPicker, true, folder));
            Check.Equal(new DialogPlan(EnterAction.CopyPath, null, folder), DialogPlanner.Plan(DialogKind.FolderPicker, false, file));
        });

        runner.Test("a Save or uncertain dialog never receives a file name", () =>
        {
            string[] files = [@"C:\a\b.pdf", @"C:\b.pdf", @"\\nas\share\x\y.docx", @"D:\Dati\Caffè Brusà\Società.pdf", @"C:\a\senza estensione"];
            foreach (var kind in new[] { DialogKind.Save, DialogKind.UncertainFileDialog, DialogKind.FolderPicker })
                foreach (var file in files)
                {
                    var plan = DialogPlanner.Plan(kind, false, file);
                    Check.True(plan.Action != EnterAction.ChooseFileInDialog, $"{kind} {file}: never 'choose file'");
                    Check.True(plan.Text is null || plan.Text.EndsWith('\\'), $"{kind} {file}: the text '{plan.Text}' must be a folder with a trailing backslash");
                    Check.True(plan.Text is null || !plan.Text.Contains(file[(file.LastIndexOf('\\') + 1)..] + @"\", StringComparison.Ordinal),
                        $"{kind} {file}: the file's own name must not be in the text");
                }
        });

        runner.Test("folders are written with a trailing backslash; parents of files", () =>
        {
            Check.Equal(@"C:\a\b\", DialogPlanner.FolderText(@"C:\a\b"));
            Check.Equal(@"C:\a\b\", DialogPlanner.FolderText(@"C:\a\b\"));
            Check.Equal(@"C:\", DialogPlanner.FolderText(@"C:\"));
            Check.Equal(@"C:\a", DialogPlanner.ParentOf(@"C:\a\b.pdf"));
            Check.Equal(@"C:\", DialogPlanner.ParentOf(@"C:\b.pdf"), "a drive root keeps its backslash");
            Check.Equal(@"\\nas\share", DialogPlanner.ParentOf(@"\\nas\share\b.pdf"));
            Check.Equal(@"\\nas\share\x", DialogPlanner.ParentOf(@"\\nas\share\x\b.pdf"));
            Check.Equal(@"C:\a\", DialogPlanner.Plan(DialogKind.Save, true, @"C:\a\").Text, "no doubled backslash");
            Check.Equal(@"C:\", DialogPlanner.Plan(DialogKind.Save, false, @"C:\b.pdf").Text);
        });

        runner.Test("paths a dialog would misread are not typed: the path is copied instead", () =>
        {
            foreach (var good in new[] { @"C:\a", @"C:\", @"z:\Il mio Drive\Clienti (2024)\a & b, c.pdf", @"\\nas\share", @"\\nas\share\a b\c" })
                Check.True(DialogPlanner.IsSafeForDialog(good), $"{good} is fine");
            foreach (var bad in new[]
                     {
                         "", "relative\\path", "C:", "C:a", @"\\?\C:\a", @"\\.\pipe\x", @"C:\a\*.pdf", @"C:\a\b?.pdf", "C:\\a\\\"b\"", @"C:\a|b", @"C:\a<b",
                         @"C:\a>b", "C:/a/b", @"C:\a:stream", "C:\\a\nb", @"\\", @"\\\x", @"C:\" + new string('a', 260),
                     })
                Check.True(!DialogPlanner.IsSafeForDialog(bad), $"[{bad}] must be refused");
            Check.Equal(EnterAction.CopyPath, DialogPlanner.Plan(DialogKind.Open, false, @"C:\a\b?.pdf").Action);
            Check.Equal(EnterAction.CopyPath, DialogPlanner.Plan(DialogKind.Save, true, @"C:\" + new string('a', 260)).Action, "too long");
            Check.Equal(259, DialogPlanner.MaxDialogPathLength);
        });

        runner.Test("reading the address bar in any language", () =>
        {
            Check.True(DialogPlanner.AddressShows(@"Address: C:\Archivio\Rossi", @"C:\Archivio\Rossi"), "English");
            Check.True(DialogPlanner.AddressShows(@"Indirizzo: C:\Archivio\Rossi", @"C:\Archivio\Rossi\"), "Italian, trailing backslash");
            Check.True(DialogPlanner.AddressShows(@"Adresse: c:\archivio\ROSSI\", @"C:\Archivio\Rossi"), "case and trailing backslash");
            Check.True(DialogPlanner.AddressShows(@"C:\Archivio\Rossi", @"C:\Archivio\Rossi"), "no label");
            Check.True(DialogPlanner.AddressShows(@"Address: \\nas\share\x", @"\\nas\share\x"), "network path");
            Check.True(DialogPlanner.AddressShows(@"Address: C:\", @"C:\"), "drive root");
            Check.True(!DialogPlanner.AddressShows(@"Address: C:\Archivio\Rossi\Contratti", @"C:\Archivio\Rossi"), "a subfolder is another place");
            Check.True(!DialogPlanner.AddressShows(@"Address: C:\Archivio\De Rossi", @"C:\Archivio\Rossi") , "another folder ending the same way");
            Check.True(!DialogPlanner.AddressShows(@"Address: Documents", @"C:\Users\x\Documents"), "a named place cannot be checked");
            Check.True(!DialogPlanner.AddressShows(null, @"C:\a") && !DialogPlanner.AddressShows("  ", @"C:\a"), "nothing to read");
        });

        runner.Test("the hint tells what Enter will do", () =>
        {
            UiText.SetLanguage("en");
            var kinds = Enum.GetValues<DialogKind>();
            foreach (var kind in kinds)
                foreach (bool isDirectory in new[] { true, false })
                {
                    string key = DialogPlanner.HintKey(kind, isDirectory);
                    Check.True(UiText.Get(key) != key, $"{kind}/{isDirectory}: text for {key}");
                }
            Check.Equal("Search.Hint", DialogPlanner.HintKey(DialogKind.None, true));
            Check.True(UiText.Get(DialogPlanner.HintKey(DialogKind.Save, false)).Contains("file name is not changed"), "Save says the name stays");
            Check.Equal(DialogPlanner.HintKey(DialogKind.Save, true), DialogPlanner.HintKey(DialogKind.UncertainFileDialog, true), "uncertain reads like Save");
            Check.True(UiText.Get(DialogPlanner.HintKey(DialogKind.Open, false)).Contains("choose this file"), "Open on a file");
        });

        runner.Test("Google document links are recognized", () =>
        {
            foreach (var name in new[] { @"C:\a\Bilancio.gsheet", "x.GDOC", "presentazione.gslides" })
                Check.True(FileKinds.IsCloudShortcut(name), name);
            foreach (var name in new[] { @"C:\a\Bilancio.xlsx", "gdoc", "x.gdoc.pdf", @"C:\cartella.gdoc\file.txt" })
                Check.True(!FileKinds.IsCloudShortcut(name), name);
        });

        runner.Group("File dialogs: carrying it out");

        runner.Test("Save dialog: the folder changes and the proposed name is back", () =>
        {
            var dialog = new FakeDialog { IsSave = true }.WithName("Fattura 2024.pdf");
            var result = DialogOperator.Run(dialog, Navigate(@"C:\Archivio\Rossi"));
            Check.Equal(DialogOutcome.Navigated, result.Outcome);
            Check.True(result.Succeeded, "success");
            Check.Equal("Fattura 2024.pdf", dialog.Name, "name as before");
            Check.Sequence([@"C:\Archivio\Rossi\"], dialog.ConfirmedWith, "confirmed once, with the folder and its backslash");
            Check.Equal(@"Address: C:\Archivio\Rossi", dialog.Address);
        });

        runner.Test("the name is preserved whatever the dialog does with the box", () =>
        {
            foreach (string name in new[] { "", "Proposto.docx", "nome modificato dall'utente", "  spazi  ", @"C:\percorso\digitato.txt" })
                foreach (bool keepsTypedText in new[] { false, true })
                    foreach (bool fights in new[] { false, true })
                    {
                        var dialog = new FakeDialog { IsSave = true, KeepsTypedText = keepsTypedText, FightsRestoreOnce = fights }.WithName(name);
                        var result = DialogOperator.Run(dialog, Navigate(@"D:\Dati\Progetti"));
                        Check.True(result.Succeeded, $"[{name}] keeps={keepsTypedText} fights={fights}: {result.Outcome}");
                        Check.Equal(name, dialog.Name, $"[{name}] keeps={keepsTypedText} fights={fights}: name");
                        Check.Equal(1, dialog.ConfirmedWith.Count, "one confirmation only");
                    }
        });

        runner.Test("if the name cannot be put back, the caller is told", () =>
        {
            var dialog = new FakeDialog { IsSave = true, FightsRestoreAlways = true }.WithName("Proposto.docx");
            var result = DialogOperator.Run(dialog, Navigate(@"C:\Archivio"));
            Check.Equal(DialogOutcome.NameNotRestored, result.Outcome);
            Check.True(!result.Succeeded, "not reported as a success");
        });

        runner.Test("without an address bar the navigation is reported as unverified", () =>
        {
            var dialog = new FakeDialog { IsSave = true, HasAddress = false }.WithName("a.txt");
            Check.Equal(DialogOutcome.NavigatedUnverified, DialogOperator.Run(dialog, Navigate(@"C:\Archivio")).Outcome);
            Check.Equal("a.txt", dialog.Name);

            // The address bar shows a name ("Documents") instead of a path: it cannot confirm, but it is not a failure.
            var named = new FakeDialog { IsSave = true, Address = "Address: Documents" }.WithName("a.txt");
            named.KeepsTypedText = false;
            var result = DialogOperator.Run(new NamedPlace(named), Navigate(@"C:\Users\x\Documents"));
            Check.Equal(DialogOutcome.NavigatedUnverified, result.Outcome);
            Check.Equal("a.txt", named.Name);
        });

        runner.Test("Open dialog: a file is chosen and the dialog closes", () =>
        {
            var dialog = new FakeDialog().WithName("");
            var plan = DialogPlanner.Plan(DialogKind.Open, false, @"C:\Archivio\Rossi\Contratto.pdf");
            Check.Equal(DialogOutcome.FileChosen, DialogOperator.Run(dialog, plan).Outcome);
            Check.Sequence([@"C:\Archivio\Rossi\Contratto.pdf"], dialog.ConfirmedWith);
            Check.True(!dialog.Exists, "closed");
        });

        runner.Test("Open dialog: a folder only navigates, and the box is left as found", () =>
        {
            var dialog = new FakeDialog().WithName("");
            var plan = DialogPlanner.Plan(DialogKind.Open, true, @"C:\Archivio\Rossi");
            Check.Equal(DialogOutcome.Navigated, DialogOperator.Run(dialog, plan).Outcome);
            Check.True(dialog.Exists, "still open");
            Check.Equal("", dialog.Name);
        });

        runner.Test("a dialog that is gone, busy or out of reach is not touched", () =>
        {
            var closed = new FakeDialog { Exists = false };
            Check.Equal(DialogOutcome.CannotReach, DialogOperator.Run(closed, Navigate(@"C:\a")).Outcome, "closed meanwhile");
            var elevated = new FakeDialog { Reachable = false }.WithName("x");
            Check.Equal(DialogOutcome.CannotReach, DialogOperator.Run(elevated, Navigate(@"C:\a")).Outcome, "administrator or hung");
            var busy = new FakeDialog { Enabled = false }.WithName("x");
            Check.Equal(DialogOutcome.CannotReach, DialogOperator.Run(busy, Navigate(@"C:\a")).Outcome, "showing a message already");
            foreach (var dialog in new[] { closed, elevated, busy })
            {
                Check.Equal(0, dialog.Written.Count, "nothing written");
                Check.Equal(0, dialog.ConfirmedWith.Count, "nothing confirmed");
            }
        });

        runner.Test("a failure half way puts the name back", () =>
        {
            var readOnly = new FakeDialog { WritesAccepted = false }.WithName("Proposto.docx");
            Check.Equal(DialogOutcome.NotAccepted, DialogOperator.Run(readOnly, Navigate(@"C:\a")).Outcome, "write refused");
            Check.Equal("Proposto.docx", readOnly.Name);

            var noButton = new FakeDialog { ConfirmWorks = false }.WithName("Proposto.docx");
            Check.Equal(DialogOutcome.NotAccepted, DialogOperator.Run(noButton, Navigate(@"C:\a")).Outcome, "confirm failed");
            Check.Equal("Proposto.docx", noButton.Name, "the typed path is not left in the box");

            var stuck = new FakeDialog { NeverNavigates = true }.WithName("Proposto.docx");
            Check.Equal(DialogOutcome.NotAccepted, DialogOperator.Run(stuck, Navigate(@"C:\a")).Outcome, "nothing happened");
            Check.Equal("Proposto.docx", stuck.Name);
            Check.True(stuck.WaitedMilliseconds >= DialogOperator.NavigationTimeoutMilliseconds, "waited the full time before giving up");

            var notTaken = new FakeDialog { NeverNavigates = true }.WithName("");
            var choose = DialogPlanner.Plan(DialogKind.Open, false, @"C:\a\b.pdf");
            Check.Equal(DialogOutcome.NotAccepted, DialogOperator.Run(notTaken, choose).Outcome, "file not taken");
            Check.Equal("", notTaken.Name, "the file path is not left in the box");
        });

        runner.Test("the dialog's own message, and an unexpected close, are reported as such", () =>
        {
            var message = new FakeDialog { IsSave = true, ShowsMessageOnConfirm = true }.WithName("Proposto.docx");
            Check.Equal(DialogOutcome.DialogShowsMessage, DialogOperator.Run(message, Navigate(@"C:\non esiste")).Outcome);
            Check.Equal("Proposto.docx", message.Name, "the name is put back under the message");

            var closes = new FakeDialog { IsSave = true, ClosesOnConfirm = true }.WithName("Proposto.docx");
            var result = DialogOperator.Run(closes, Navigate(@"C:\a"));
            Check.Equal(DialogOutcome.ClosedUnexpectedly, result.Outcome);
            Check.True(!result.Succeeded, "never a success");

            var openMessage = new FakeDialog { ShowsMessageOnConfirm = true }.WithName("");
            Check.Equal(DialogOutcome.DialogShowsMessage,
                DialogOperator.Run(openMessage, DialogPlanner.Plan(DialogKind.Open, false, @"C:\a\b.pdf")).Outcome);
        });

        runner.Test("plans that are not for a dialog are refused", () =>
        {
            var dialog = new FakeDialog();
            Check.Throws<ArgumentException>(() => DialogOperator.Run(dialog, DialogPlanner.Plan(DialogKind.None, true, @"C:\a")), "open normally");
            Check.Throws<ArgumentException>(() => DialogOperator.Run(dialog, DialogPlanner.Plan(DialogKind.FolderPicker, true, @"C:\a")), "copy path");
            Check.Equal(0, dialog.Written.Count);
        });
    }
}
