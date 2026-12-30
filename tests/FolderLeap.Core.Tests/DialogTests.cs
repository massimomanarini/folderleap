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

    /// <summary>
    /// A dialog with a message queue, on a clock that only moves when the procedure waits.
    /// Its thread can be busy for a while: then it answers nothing, and a confirm stays in the queue and is
    /// handled when the thread is free again, with whatever the name box holds at that moment.
    /// That late confirm is what the procedure must never let meet a real file name.
    /// </summary>
    sealed class FakeDialog : IDialogChannel
    {
        // What kind of dialog, and what it shows.
        public bool IsSave = true;
        public string Name = "";
        public string CurrentFolder = @"C:\Start";
        public bool HasAddress = true, FriendlyAddress;

        // How it behaves.
        public bool Reachable = true, WritesAccepted = true, ConfirmDelivered = true;
        public bool KeepsTypedText, RestoresOwnName, FightsRestoreOnce, FightsRestoreAlways;
        public bool ClosesOnConfirm, MessageDuringConfirm, MessageAfterConfirm, IgnoresConfirm;
        public long BusyFrom = long.MaxValue, BusyUntil = long.MaxValue;

        // What happened.
        public long Now;
        public readonly List<string> Written = [];
        public readonly List<string> ConfirmedWith = [];
        bool _exists = true, _enabled = true, _confirmQueued, _fought;
        string _nameBeforeTyping = "";

        public FakeDialog WithName(string name)
        {
            Name = name;
            _nameBeforeTyping = name;
            return this;
        }

        public FakeDialog BusyBetween(long from, long until)
        {
            BusyFrom = from;
            BusyUntil = until;
            return this;
        }

        /// <summary>Time passes without the procedure: queued work gets done.</summary>
        public void Advance(long milliseconds)
        {
            Now += milliseconds;
            Pump();
        }

        bool Busy => Now >= BusyFrom && Now < BusyUntil;

        void Pump()
        {
            if (_confirmQueued && !Busy && _exists)
            {
                _confirmQueued = false;
                Handle();
            }
        }

        /// <summary>A sent message: answered at once by a free thread, not at all by a busy one.</summary>
        bool Served(int costWhenBusy)
        {
            Pump();
            if (!Reachable || !_exists) return false;
            if (!Busy) return true;
            Advance(costWhenBusy);
            return false;
        }

        public bool Exists { get { Pump(); return _exists; } }

        public bool Enabled { get { Pump(); return _enabled; } }

        public string? ReadName() => Served(700) ? Name : null;

        public string? ReadAddress() =>
            !HasAddress || !Served(700) ? null : "Address: " + (FriendlyAddress ? "Documents" : CurrentFolder);

        public bool WriteName(string text)
        {
            if (!Served(1500) || !WritesAccepted) return false;
            Written.Add(text);
            if (FightsRestoreAlways && ConfirmedWith.Count > 0) return true;      // pretends, but keeps its own text
            Name = text;
            return true;
        }

        public ConfirmResult Confirm(int timeoutMilliseconds)
        {
            Pump();
            if (!Reachable || !_exists || !ConfirmDelivered) return ConfirmResult.NotDelivered;
            if (Busy)
            {
                _confirmQueued = true;
                if (BusyUntil - Now > timeoutMilliseconds) { Advance(timeoutMilliseconds); return ConfirmResult.Unknown; }
                Advance(BusyUntil - Now);       // the thread becomes free in time and handles the confirm
                return ConfirmResult.Processed;
            }
            if (MessageDuringConfirm)
            {
                // The dialog shows its own message box from inside the confirm: the caller gets no answer.
                ConfirmedWith.Add(Name);
                _enabled = false;
                Advance(timeoutMilliseconds);
                return ConfirmResult.Unknown;
            }
            Handle();
            return ConfirmResult.Processed;
        }

        /// <summary>The dialog acts on its confirm button, using the name box as it is right now.</summary>
        void Handle()
        {
            ConfirmedWith.Add(Name);
            if (IgnoresConfirm) return;
            if (ClosesOnConfirm) { _exists = false; return; }
            if (MessageAfterConfirm) { _enabled = false; return; }
            if (Name.EndsWith('\\'))
            {
                CurrentFolder = Name.Length > 3 ? Name.TrimEnd('\\') : Name;
                // Real dialogs differ here: some clear the box, some put their old name back, some leave the path.
                if (RestoresOwnName) Name = _nameBeforeTyping;
                else if (!KeepsTypedText) Name = "";
                return;
            }
            // Anything else is taken as a file name: a Save dialog saves, an Open dialog opens. Both close.
            _exists = false;
        }

        public void Wait(int milliseconds)
        {
            Advance(milliseconds);
            if (FightsRestoreOnce && !_fought && ConfirmedWith.Count > 0 && Written.Count >= 2 && !Busy)
            {
                _fought = true;
                Name = "";              // the dialog rewrites the box a moment after the folder has loaded
            }
        }

        /// <summary>True if the dialog ever acted on its confirm button with something that is not a folder path.</summary>
        public bool ConfirmedAFileName => ConfirmedWith.Any(text => !text.EndsWith('\\'));
    }

    static void AssertNoFileNameConfirmed(FakeDialog dialog, string context)
    {
        dialog.Advance(10 * 60 * 1000);         // let anything still queued happen
        Check.True(!dialog.ConfirmedAFileName,
            $"{context}: the dialog confirmed with [{string.Join("] [", dialog.ConfirmedWith)}]: a file name reached a confirm");
    }

    /// <summary>A navigation through the name box: it exists for Open dialogs only.</summary>
    static DialogPlan Navigate(string folder) => DialogPlanner.Plan(DialogKind.Open, true, folder);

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
            Check.Equal(new DialogPlan(DialogKind.None, EnterAction.OpenNormally, null, null), DialogPlanner.Plan(DialogKind.None, true, folder));
            Check.Equal(new DialogPlan(DialogKind.Open, EnterAction.NavigateDialog, folder + @"\", folder), DialogPlanner.Plan(DialogKind.Open, true, folder));
            Check.Equal(new DialogPlan(DialogKind.Open, EnterAction.ChooseFileInDialog, file, folder), DialogPlanner.Plan(DialogKind.Open, false, file));
            Check.Equal(new DialogPlan(DialogKind.Save, EnterAction.NavigateByAddressBar, null, folder), DialogPlanner.Plan(DialogKind.Save, true, folder), "Save, folder");
            Check.Equal(new DialogPlan(DialogKind.Save, EnterAction.NavigateByAddressBar, null, folder), DialogPlanner.Plan(DialogKind.Save, false, file), "Save, file: its folder only");
            foreach (var kind in new[] { DialogKind.UncertainFileDialog, DialogKind.FolderPicker })
            {
                Check.Equal(new DialogPlan(kind, EnterAction.CopyPath, null, folder), DialogPlanner.Plan(kind, true, folder), $"{kind}, folder");
                Check.Equal(new DialogPlan(kind, EnterAction.CopyPath, null, folder), DialogPlanner.Plan(kind, false, file), $"{kind}, file");
            }
        });

        runner.Test("the confirm button is out of reach for anything but an Open dialog", () =>
        {
            string[] paths = [@"C:\a\b.pdf", @"C:\b.pdf", @"\\nas\share\x\y.docx", @"D:\Dati\Caffè Brusà\Società.pdf", @"C:\a\senza estensione", @"C:\a\b"];
            foreach (var kind in Enum.GetValues<DialogKind>())
                foreach (var path in paths)
                    foreach (bool isDirectory in new[] { true, false })
                    {
                        var plan = DialogPlanner.Plan(kind, isDirectory, path);
                        string context = $"{kind}, {(isDirectory ? "folder" : "file")} {path}";
                        Check.Equal(kind, plan.Kind, context);
                        if (kind == DialogKind.Open) continue;

                        // 1. The planner never asks for it.
                        Check.True(!plan.UsesConfirm, $"{context}: the plan must not use the confirm button");
                        Check.True(plan.Text is null, $"{context}: nothing is to be written in the name box, but the plan says [{plan.Text}]");

                        // 2. The procedure refuses it, whatever plan it is handed, and touches nothing.
                        DialogPlan[] attempts =
                        [
                            plan,
                            new DialogPlan(kind, EnterAction.NavigateDialog, @"C:\a\", @"C:\a"),
                            new DialogPlan(kind, EnterAction.ChooseFileInDialog, @"C:\a\b.pdf", @"C:\a"),
                            plan with { Action = EnterAction.NavigateDialog, Text = @"C:\a\" },
                        ];
                        foreach (var attempt in attempts)
                        {
                            var dialog = new FakeDialog().WithName("Proposto.docx");
                            Check.Throws<ArgumentException>(() => DialogOperator.Run(dialog, attempt), $"{context}: {attempt.Action} must be refused");
                            Check.Equal(0, dialog.Written.Count + dialog.ConfirmedWith.Count, $"{context}: nothing written, nothing confirmed");
                            Check.Equal(0L, dialog.Now, $"{context}: not even a wait");
                        }
                    }

            // The address bar procedure, in turn, takes only its own kind of plan.
            var address = new FakeAddressDialog();
            Check.Throws<ArgumentException>(() => AddressBarOperator.Run(address, DialogPlanner.Plan(DialogKind.Open, true, @"C:\a")), "an Open plan");
            Check.Throws<ArgumentException>(() => AddressBarOperator.Run(address, DialogPlanner.Plan(DialogKind.FolderPicker, true, @"C:\a")), "a copy plan");
            Check.Equal(0, address.Events.Count);
            Check.Equal(DialogOutcome.Navigated, AddressBarOperator.Run(address, DialogPlanner.Plan(DialogKind.Save, false, @"C:\a\b.pdf")).Outcome);
            Check.Equal(@"C:\a", address.CurrentFolder, "a file takes the dialog to its folder");
            Check.Equal("Proposto.docx", address.Name);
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
            Check.Equal(@"C:\a\", DialogPlanner.Plan(DialogKind.Open, true, @"C:\a\").Text, "no doubled backslash");
            Check.Equal(@"C:\", DialogPlanner.Plan(DialogKind.Save, false, @"C:\b.pdf").Folder, "a file in the root of a drive");
            Check.Equal(@"C:\a", DialogPlanner.Plan(DialogKind.Save, true, @"C:\a\").Folder, "the address bar gets the folder without a trailing backslash");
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
            Check.Equal(EnterAction.CopyPath, DialogPlanner.Plan(DialogKind.Save, false, @"C:\a\b*.pdf").Action, "a Save dialog too");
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

        runner.Test("the hint tells what Enter will do, and matches what is done", () =>
        {
            UiText.SetLanguage("en");
            foreach (var kind in Enum.GetValues<DialogKind>())
                foreach (bool isDirectory in new[] { true, false })
                {
                    string key = DialogPlanner.HintKey(kind, isDirectory);
                    string text = UiText.Get(key);
                    Check.True(text != key, $"{kind}/{isDirectory}: text for {key}");
                    var action = DialogPlanner.Plan(kind, isDirectory, isDirectory ? @"C:\a\b" : @"C:\a\b\c.pdf").Action;
                    Check.Equal(action == EnterAction.CopyPath, text.Contains("copy the folder path"), $"{kind}/{isDirectory}: 'copy' is said exactly when the path is copied");
                }
            Check.Equal("Search.Hint", DialogPlanner.HintKey(DialogKind.None, true));
            Check.True(UiText.Get(DialogPlanner.HintKey(DialogKind.Save, true)).Contains("file name is not changed"), "Save, folder: the name stays");
            Check.True(UiText.Get(DialogPlanner.HintKey(DialogKind.Save, false)).Contains("file name is not changed"), "Save, file: the name stays");
            Check.True(UiText.Get(DialogPlanner.HintKey(DialogKind.Open, false)).Contains("choose this file"), "Open on a file");
            UiText.SetLanguage("it");
            Check.True(UiText.Get(DialogPlanner.HintKey(DialogKind.Save, true)).Contains("il nome del file non cambia"), "Italian too");
            UiText.SetLanguage("en");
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
            var dialog = new FakeDialog().WithName("Fattura 2024.pdf");
            var result = DialogOperator.Run(dialog, Navigate(@"C:\Archivio\Rossi"));
            Check.Equal(DialogOutcome.Navigated, result.Outcome);
            Check.True(result.Succeeded, "success");
            Check.Equal("Fattura 2024.pdf", dialog.Name, "name as before");
            Check.Sequence([@"C:\Archivio\Rossi\"], dialog.ConfirmedWith, "confirmed once, with the folder and its backslash");
            Check.Equal(@"C:\Archivio\Rossi", dialog.CurrentFolder);
            AssertNoFileNameConfirmed(dialog, "plain navigation");
        });

        runner.Test("already in the wanted folder: nothing is written and nothing is confirmed", () =>
        {
            foreach (string shown in new[] { @"C:\Archivio\Rossi", @"c:\archivio\ROSSI" })
            {
                var dialog = new FakeDialog { CurrentFolder = shown }.WithName("Fattura 2024.pdf");
                var result = DialogOperator.Run(dialog, Navigate(@"C:\Archivio\Rossi"));
                Check.Equal(DialogOutcome.Navigated, result.Outcome);
                Check.Equal(0, dialog.Written.Count, "nothing written");
                Check.Equal(0, dialog.ConfirmedWith.Count, "nothing confirmed");
                Check.Equal("Fattura 2024.pdf", dialog.Name);
                Check.Equal(0L, dialog.Now, "and no waiting");
            }
        });

        runner.Test("already in the wanted folder, but the address bar shows only a name", () =>
        {
            // The bar says "Documents", so FolderLeap cannot know it is already there. It navigates, which is
            // harmless, and the name comes back only after the dialog has handled the confirm.
            var dialog = new FakeDialog { CurrentFolder = @"C:\Users\x\Documents", FriendlyAddress = true }.WithName("Proposto.docx");
            var result = DialogOperator.Run(dialog, Navigate(@"C:\Users\x\Documents"));
            Check.Equal(DialogOutcome.NavigatedUnverified, result.Outcome);
            Check.Equal("Proposto.docx", dialog.Name);
            Check.Sequence([@"C:\Users\x\Documents\"], dialog.ConfirmedWith);
            AssertNoFileNameConfirmed(dialog, "friendly address, same folder");
        });

        runner.Test("a slow dialog that answers within the time limit: the name is restored after, not before", () =>
        {
            // Busy only from the confirm on: handled 8 seconds later, inside the limit.
            var slow = new SlowAtConfirm(new FakeDialog().WithName("Proposto.docx"), busyFor: 8000);
            var result = DialogOperator.Run(slow, Navigate(@"C:\Archivio"));
            Check.Equal(DialogOutcome.Navigated, result.Outcome);
            Check.Equal("Proposto.docx", slow.Dialog.Name);
            Check.True(slow.Dialog.Now >= 8000, "the procedure waited for the dialog");
            AssertNoFileNameConfirmed(slow.Dialog, "slow confirm inside the limit");
        });

        runner.Test("a dialog that answers after the time limit: the name box is NOT restored", () =>
        {
            var slow = new SlowAtConfirm(new FakeDialog().WithName("Proposto.docx"), busyFor: 60000);
            var result = DialogOperator.Run(slow, Navigate(@"C:\Archivio"));
            Check.Equal(DialogOutcome.NoAnswer, result.Outcome);
            Check.True(!result.Succeeded, "not a success");
            Check.Equal(@"C:\Archivio\", slow.Dialog.Name, "the folder path is left in the box: a late confirm can only navigate");
            Check.Sequence([@"C:\Archivio\"], slow.Dialog.Written, "nothing was written after the confirm");

            slow.Dialog.Advance(120000);        // the confirm is finally handled
            Check.Sequence([@"C:\Archivio\"], slow.Dialog.ConfirmedWith, "it navigated, and did not save");
            Check.True(slow.Dialog.Exists, "the dialog is still open");
            Check.Equal(@"C:\Archivio", slow.Dialog.CurrentFolder);
        });

        runner.Test("a dialog that never answers: the name box is NOT restored", () =>
        {
            var slow = new SlowAtConfirm(new FakeDialog().WithName("Proposto.docx"), busyFor: long.MaxValue / 4);
            Check.Equal(DialogOutcome.NoAnswer, DialogOperator.Run(slow, Navigate(@"C:\Archivio")).Outcome);
            Check.Equal(@"C:\Archivio\", slow.Dialog.Name);
            Check.Equal(1, slow.Dialog.Written.Count, "one write only");
            AssertNoFileNameConfirmed(slow.Dialog, "never answers");
        });

        runner.Test("the dialog's own message during the confirm: nothing more is written", () =>
        {
            var dialog = new FakeDialog { MessageDuringConfirm = true }.WithName("Proposto.docx");
            Check.Equal(DialogOutcome.NoAnswer, DialogOperator.Run(dialog, Navigate(@"C:\non esiste")).Outcome);
            Check.Sequence([@"C:\non esiste\"], dialog.Written, "the name is not put back while the confirm may still be running");
            AssertNoFileNameConfirmed(dialog, "message during confirm");

            var after = new FakeDialog { MessageAfterConfirm = true }.WithName("Proposto.docx");
            Check.Equal(DialogOutcome.DialogShowsMessage, DialogOperator.Run(after, Navigate(@"C:\non esiste")).Outcome);
            Check.Equal("Proposto.docx", after.Name, "the confirm was handled: the name is put back under the message");
            AssertNoFileNameConfirmed(after, "message after confirm");
        });

        runner.Test("the name is preserved whatever the dialog does with the box", () =>
        {
            foreach (string name in new[] { "", "Proposto.docx", "nome modificato dall'utente", "  spazi  ", @"C:\percorso\digitato.txt" })
                foreach (int mode in new[] { 0, 1, 2 })
                    foreach (bool fights in new[] { false, true })
                        foreach (bool hasAddress in new[] { true, false })
                        {
                            var dialog = new FakeDialog
                            {
                                KeepsTypedText = mode == 1, RestoresOwnName = mode == 2, FightsRestoreOnce = fights, HasAddress = hasAddress,
                            }.WithName(name);
                            string context = $"[{name}] mode={mode} fights={fights} address={hasAddress}";
                            var result = DialogOperator.Run(dialog, Navigate(@"D:\Dati\Progetti"));
                            Check.True(result.Succeeded, $"{context}: {result.Outcome}");
                            Check.Equal(hasAddress ? DialogOutcome.Navigated : DialogOutcome.NavigatedUnverified, result.Outcome, context);
                            Check.Equal(name, dialog.Name, $"{context}: name");
                            Check.Sequence([@"D:\Dati\Progetti\"], dialog.ConfirmedWith, $"{context}: one confirmation, with the folder");
                            AssertNoFileNameConfirmed(dialog, context);
                        }
        });

        runner.Test("if the name cannot be put back, the caller is told", () =>
        {
            var dialog = new FakeDialog { FightsRestoreAlways = true }.WithName("Proposto.docx");
            var result = DialogOperator.Run(dialog, Navigate(@"C:\Archivio"));
            Check.Equal(DialogOutcome.NameNotRestored, result.Outcome);
            Check.True(!result.Succeeded, "not reported as a success");
            AssertNoFileNameConfirmed(dialog, "name not restored");
        });

        runner.Test("Open dialog: a file is chosen and the dialog closes", () =>
        {
            var dialog = new FakeDialog { IsSave = false }.WithName("");
            var plan = DialogPlanner.Plan(DialogKind.Open, false, @"C:\Archivio\Rossi\Contratto.pdf");
            Check.Equal(DialogOutcome.FileChosen, DialogOperator.Run(dialog, plan).Outcome);
            Check.Sequence([@"C:\Archivio\Rossi\Contratto.pdf"], dialog.ConfirmedWith);
            Check.True(!dialog.Exists, "closed");
        });

        runner.Test("Open dialog: a folder only navigates, and the box is left as found", () =>
        {
            var dialog = new FakeDialog { IsSave = false }.WithName("");
            var plan = DialogPlanner.Plan(DialogKind.Open, true, @"C:\Archivio\Rossi");
            Check.Equal(DialogOutcome.Navigated, DialogOperator.Run(dialog, plan).Outcome);
            Check.True(dialog.Exists, "still open");
            Check.Equal("", dialog.Name);
        });

        runner.Test("Open dialog that does not answer: the file path is left for the user, nothing else is written", () =>
        {
            var slow = new SlowAtConfirm(new FakeDialog { IsSave = false }.WithName(""), busyFor: 60000);
            var plan = DialogPlanner.Plan(DialogKind.Open, false, @"C:\Archivio\b.pdf");
            Check.Equal(DialogOutcome.NoAnswer, DialogOperator.Run(slow, plan).Outcome);
            Check.Sequence([@"C:\Archivio\b.pdf"], slow.Dialog.Written);
            slow.Dialog.Advance(120000);
            Check.Sequence([@"C:\Archivio\b.pdf"], slow.Dialog.ConfirmedWith, "the late confirm opens the file the user asked for");
        });

        runner.Test("a dialog that is gone, busy or out of reach is not touched", () =>
        {
            var closed = new FakeDialog { ClosesOnConfirm = true };
            closed.Confirm(1);                                  // closes it
            Check.True(!closed.Exists, "test setup: closed");
            closed.ConfirmedWith.Clear();
            Check.Equal(DialogOutcome.CannotReach, DialogOperator.Run(closed, Navigate(@"C:\a")).Outcome, "closed meanwhile");
            var elevated = new FakeDialog { Reachable = false }.WithName("x");
            Check.Equal(DialogOutcome.CannotReach, DialogOperator.Run(elevated, Navigate(@"C:\a")).Outcome, "administrator");
            var hung = new FakeDialog().WithName("x").BusyBetween(0, long.MaxValue / 4);
            Check.Equal(DialogOutcome.CannotReach, DialogOperator.Run(hung, Navigate(@"C:\a")).Outcome, "not answering");
            var showing = new FakeDialog { MessageAfterConfirm = true }.WithName("x");
            showing.Confirm(1);                                 // now it shows a message box
            showing.ConfirmedWith.Clear();
            Check.Equal(DialogOutcome.CannotReach, DialogOperator.Run(showing, Navigate(@"C:\a")).Outcome, "showing a message already");
            foreach (var dialog in new[] { closed, elevated, hung, showing })
            {
                Check.Equal(0, dialog.Written.Count, "nothing written");
                Check.Equal(0, dialog.ConfirmedWith.Count, "nothing confirmed");
            }
        });

        runner.Test("a failure before the confirm puts the name back", () =>
        {
            var readOnly = new FakeDialog { WritesAccepted = false }.WithName("Proposto.docx");
            Check.Equal(DialogOutcome.NotAccepted, DialogOperator.Run(readOnly, Navigate(@"C:\a")).Outcome, "write refused");
            Check.Equal("Proposto.docx", readOnly.Name);

            var noButton = new FakeDialog { ConfirmDelivered = false }.WithName("Proposto.docx");
            Check.Equal(DialogOutcome.NotAccepted, DialogOperator.Run(noButton, Navigate(@"C:\a")).Outcome, "confirm certainly not delivered");
            Check.Equal("Proposto.docx", noButton.Name, "the typed path is not left in the box");
            Check.Equal(0, noButton.ConfirmedWith.Count);

            var notTaken = new FakeDialog { IsSave = false, IgnoresConfirm = true }.WithName("");
            var choose = DialogPlanner.Plan(DialogKind.Open, false, @"C:\a\b.pdf");
            Check.Equal(DialogOutcome.NotAccepted, DialogOperator.Run(notTaken, choose).Outcome, "file not taken");
            Check.Equal("", notTaken.Name, "the file path is not left in the box");
        });

        runner.Test("an unexpected close is reported as such", () =>
        {
            var closes = new FakeDialog { ClosesOnConfirm = true }.WithName("Proposto.docx");
            var result = DialogOperator.Run(closes, Navigate(@"C:\a"));
            Check.Equal(DialogOutcome.ClosedUnexpectedly, result.Outcome);
            Check.True(!result.Succeeded, "never a success");
            Check.Sequence([@"C:\a\"], closes.ConfirmedWith, "and even then only a folder was confirmed");

            var openMessage = new FakeDialog { IsSave = false, MessageAfterConfirm = true }.WithName("");
            Check.Equal(DialogOutcome.DialogShowsMessage,
                DialogOperator.Run(openMessage, DialogPlanner.Plan(DialogKind.Open, false, @"C:\a\b.pdf")).Outcome);
        });

        runner.Test("5000 random dialogs: a navigation never confirms with anything but the folder", () =>
        {
            var random = new Random(20261231);
            string[] names = ["", "Proposto.docx", "nome utente.txt", @"C:\vecchio\percorso.txt", "senza estensione"];
            string[] folders = [@"C:\Archivio", @"C:\Archivio\Rossi\Contratti", @"\\nas\share\x", @"C:\", @"D:\Dati (2024)"];
            var outcomes = new Dictionary<DialogOutcome, int>();
            for (int i = 0; i < 5000; i++)
            {
                string name = names[random.Next(names.Length)];
                string folder = folders[random.Next(folders.Length)];
                var dialog = new FakeDialog
                {
                    CurrentFolder = random.Next(5) == 0 ? folder : @"C:\Start",
                    HasAddress = random.Next(4) > 0,
                    FriendlyAddress = random.Next(5) == 0,
                    Reachable = random.Next(25) > 0,
                    WritesAccepted = random.Next(20) > 0,
                    ConfirmDelivered = random.Next(20) > 0,
                    KeepsTypedText = random.Next(3) == 0,
                    RestoresOwnName = random.Next(3) == 0,
                    FightsRestoreOnce = random.Next(4) == 0,
                    FightsRestoreAlways = random.Next(25) == 0,
                    ClosesOnConfirm = random.Next(30) == 0,
                    MessageDuringConfirm = random.Next(12) == 0,
                    MessageAfterConfirm = random.Next(12) == 0,
                    IgnoresConfirm = random.Next(20) == 0,
                }.WithName(name);
                if (random.Next(2) == 0)
                {
                    long from = random.Next(0, 4000);
                    dialog.BusyBetween(from, from + (random.Next(3) == 0 ? long.MaxValue / 4 : random.Next(1, 60000)));
                }
                IDialogChannel channel = random.Next(3) == 0 ? new SlowAtConfirm(dialog, random.Next(1, 60000)) : dialog;
                // A navigation through the name box. The dialog model still counts any confirm with a file name
                // as the disaster it would be in a Save dialog: the rule is about the name box, whatever the dialog.
                var plan = DialogPlanner.Plan(DialogKind.Open, true, folder);
                string context = $"run {i}: name [{name}], folder [{folder}], plan [{plan.Text}]";

                var result = DialogOperator.Run(channel, plan);
                outcomes[result.Outcome] = outcomes.GetValueOrDefault(result.Outcome) + 1;

                string nameAtReturn = dialog.Name;
                AssertNoFileNameConfirmed(dialog, context + $", outcome {result.Outcome}");
                Check.True(dialog.Written.All(text => text == plan.Text || text == name), $"{context}: only the folder or the original name is ever written");
                if (result.Succeeded) Check.Equal(name, nameAtReturn, $"{context}: success means the name is as before");
                if (result.Outcome == DialogOutcome.NoAnswer)
                    Check.Equal(plan.Text, dialog.Written[^1], $"{context}: after 'no answer' the last thing written is the folder");
            }
            Check.True(outcomes.GetValueOrDefault(DialogOutcome.Navigated) > 300, $"enough plain successes: {Summary(outcomes)}");
            Check.True(outcomes.GetValueOrDefault(DialogOutcome.NoAnswer) > 300, $"enough unanswered confirms: {Summary(outcomes)}");
            Check.True(outcomes.Count >= 6, $"a variety of outcomes: {Summary(outcomes)}");
        });

        runner.Test("plans that are not for the name box are refused", () =>
        {
            var dialog = new FakeDialog();
            Check.Throws<ArgumentException>(() => DialogOperator.Run(dialog, DialogPlanner.Plan(DialogKind.None, true, @"C:\a")), "open normally");
            Check.Throws<ArgumentException>(() => DialogOperator.Run(dialog, DialogPlanner.Plan(DialogKind.Open, true, @"C:\a\*")), "copy path");
            Check.Throws<ArgumentException>(() => DialogOperator.Run(dialog, new DialogPlan(DialogKind.Open, EnterAction.NavigateByAddressBar, null, @"C:\a")), "address bar");
            Check.Equal(0, dialog.Written.Count);
        });
    }

    /// <summary>A dialog with an address bar, for the route that never touches the name box.</summary>
    sealed class FakeAddressDialog : IAddressBarChannel
    {
        public string Name = "Proposto.docx", CurrentFolder = @"C:\Start", AddressBox = "";
        public bool Reachable = true, ActivationWorks = true, BoxAppears = true, WritesAccepted = true, EnterAllowed = true;
        public bool EnterNavigates = true, ClosesOnEnter, MessageOnEnter, ChangesNameOnNavigate;
        public int BoxAppearsAfter;
        public readonly List<string> Events = [];
        bool _exists = true, _enabled = true, _editing;
        int _waitedSinceActivate;

        public bool Exists => _exists;
        public bool Enabled => _enabled;
        public string? ReadName() => Reachable && _exists ? Name : null;
        public string? ReadAddress() => Reachable && _exists ? "Indirizzo: " + CurrentFolder : null;

        public bool Activate()
        {
            Events.Add("activate");
            if (!ActivationWorks) return false;
            _editing = BoxAppears;
            _waitedSinceActivate = 0;
            return true;
        }

        public bool AddressBoxReady() => _exists && _editing && _waitedSinceActivate >= BoxAppearsAfter;
        public string? ReadAddressBox() => AddressBoxReady() ? AddressBox : null;

        public bool WriteAddressBox(string text)
        {
            Events.Add("write " + text);
            if (!AddressBoxReady() || !WritesAccepted) return false;
            AddressBox = text;
            return true;
        }

        public bool PressEnterInAddressBox()
        {
            if (!EnterAllowed || !AddressBoxReady()) { Events.Add("enter refused"); return false; }
            Events.Add("enter");
            if (ClosesOnEnter) { _exists = false; return true; }
            if (MessageOnEnter) { _enabled = false; return true; }
            if (EnterNavigates)
            {
                CurrentFolder = AddressBox;
                _editing = false;
                if (ChangesNameOnNavigate) Name = "";
            }
            return true;
        }

        public void CancelAddressBox()
        {
            Events.Add("cancel");
            _editing = false;
        }

        public void Wait(int milliseconds) => _waitedSinceActivate += milliseconds;
    }

    public static void RegisterAddressBar(TestRunner runner)
    {
        runner.Group("File dialogs: moving through the address bar");

        runner.Test("the dialog moves; the name box is never part of it", () =>
        {
            var dialog = new FakeAddressDialog { BoxAppearsAfter = 300 };
            var result = AddressBarOperator.Run(dialog, @"C:\Archivio\Rossi");
            Check.Equal(DialogOutcome.Navigated, result.Outcome);
            Check.Equal(@"C:\Archivio\Rossi", dialog.CurrentFolder);
            Check.Equal("Proposto.docx", dialog.Name);
            Check.Sequence(["activate", @"write C:\Archivio\Rossi", "enter"], dialog.Events);
        });

        runner.Test("already in the folder: nothing at all is done", () =>
        {
            var dialog = new FakeAddressDialog { CurrentFolder = @"c:\archivio\ROSSI" };
            Check.Equal(DialogOutcome.Navigated, AddressBarOperator.Run(dialog, @"C:\Archivio\Rossi").Outcome);
            Check.Equal(0, dialog.Events.Count);
        });

        runner.Test("every way it can fail leaves the dialog where it was, with its name", () =>
        {
            (string What, FakeAddressDialog Dialog, DialogOutcome Expected, string[] Events)[] cases =
            [
                ("out of reach", new FakeAddressDialog { Reachable = false }, DialogOutcome.CannotReach, []),
                ("activation not possible", new FakeAddressDialog { ActivationWorks = false }, DialogOutcome.NotAccepted, ["activate"]),
                ("the text box never appears", new FakeAddressDialog { BoxAppears = false }, DialogOutcome.NotAccepted, ["activate"]),
                ("the text is refused", new FakeAddressDialog { WritesAccepted = false }, DialogOutcome.NotAccepted, ["activate", @"write C:\a", "cancel"]),
                ("Enter is not safe to press", new FakeAddressDialog { EnterAllowed = false }, DialogOutcome.NotAccepted, ["activate", @"write C:\a", "enter refused", "cancel"]),
                ("Enter does nothing", new FakeAddressDialog { EnterNavigates = false }, DialogOutcome.NotAccepted, ["activate", @"write C:\a", "enter", "cancel"]),
            ];
            foreach (var (what, dialog, expected, events) in cases)
            {
                var result = AddressBarOperator.Run(dialog, @"C:\a");
                Check.Equal(expected, result.Outcome, what);
                Check.True(!result.Succeeded, what + ": not a success");
                Check.Sequence(events, dialog.Events, what + ": what was done");
                Check.Equal(@"C:\Start", dialog.CurrentFolder, what + ": folder");
                Check.Equal("Proposto.docx", dialog.Name, what + ": name");
                Check.True(dialog.Exists, what + ": still open");
            }
        });

        runner.Test("a close, a message, or a changed name are reported as such", () =>
        {
            Check.Equal(DialogOutcome.ClosedUnexpectedly, AddressBarOperator.Run(new FakeAddressDialog { ClosesOnEnter = true }, @"C:\a").Outcome);
            Check.Equal(DialogOutcome.DialogShowsMessage, AddressBarOperator.Run(new FakeAddressDialog { MessageOnEnter = true }, @"C:\a").Outcome);
            var renamed = new FakeAddressDialog { ChangesNameOnNavigate = true };
            Check.Equal(DialogOutcome.NameNotRestored, AddressBarOperator.Run(renamed, @"C:\a").Outcome, "the dialog changed its own name box");
            Check.Equal(1, renamed.Events.Count(e => e.StartsWith("write", StringComparison.Ordinal)), "and FolderLeap did not write it back");
        });

        runner.Test("unsafe paths are refused before anything is done", () =>
        {
            var dialog = new FakeAddressDialog();
            Check.Throws<ArgumentException>(() => AddressBarOperator.Run(dialog, @"C:\a\*.pdf"), "wildcard");
            Check.Throws<ArgumentException>(() => AddressBarOperator.Run(dialog, "relative"), "relative");
            Check.Equal(0, dialog.Events.Count);
        });
    }

    static string Summary(Dictionary<DialogOutcome, int> outcomes) =>
        string.Join(", ", outcomes.OrderBy(p => p.Key).Select(p => $"{p.Key} {p.Value}"));

    /// <summary>A dialog whose thread becomes busy at the very moment the confirm is issued, for a given time.</summary>
    sealed class SlowAtConfirm(FakeDialog dialog, long busyFor) : IDialogChannel
    {
        public FakeDialog Dialog => dialog;
        public bool Exists => dialog.Exists;
        public bool Enabled => dialog.Enabled;
        public string? ReadName() => dialog.ReadName();
        public bool WriteName(string text) => dialog.WriteName(text);
        public string? ReadAddress() => dialog.ReadAddress();
        public void Wait(int milliseconds) => dialog.Wait(milliseconds);

        public ConfirmResult Confirm(int timeoutMilliseconds)
        {
            dialog.BusyBetween(dialog.Now, dialog.Now + busyFor);
            return dialog.Confirm(timeoutMilliseconds);
        }
    }
}
