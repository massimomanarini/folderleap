<img src="docs/images/folderleap.png" width="96" alt="FolderLeap icon">

**English** | [Italiano](README.it.md)

# FolderLeap

**English** | [Italiano](README.it.md)

Instant folder and file search for Windows. Type two words, land in the right folder, from any app.

![Attaching a file in Gmail: the file dialog opens, two words in FolderLeap, Enter, and the dialog is in the right folder](docs/images/demo.gif)

> **Status: public preview (0.1.2, not released yet).** Search, tray icon, hotkey, settings, Open and Save dialogs, and drag and drop work on Windows 11. Old-style file dialogs and folder pickers are not driven: FolderLeap copies the path for you to paste. What has been tested with which program is in the [compatibility table](docs/compatibility.md). Versions 0.1.1 and 0.1.2, not released yet, change how archives are indexed and kept up to date: they pass the automatic tests, but nobody has tried them by hand yet, and the figures below come from a benchmark, not from real disks. The specification is in [docs/spec.md](docs/spec.md) and the build and test instructions in [docs/testing.md](docs/testing.md) (both in Italian).

## Download

**[Download FolderLeap for Windows](https://github.com/massimomanarini/folderleap/releases)**, from the Releases page. Take one of the two:

- **Setup** (`FolderLeap-<version>-setup.exe`): installs for the current user, no administrator rights needed.
- **Zip** (`FolderLeap-<version>-win-x64.zip`): the program alone, runs from any folder.

Requires 64-bit Windows; nothing else needs to be installed. FolderLeap has been tested on Windows 11 only: Windows 10 is expected to work but has not been tested. The files are not digitally signed, so Windows SmartScreen may warn on first run ("More info", then "Run anyway"). Each release includes SHA-256 checksums.

## The idea

If your files are organized by client, case or project, you walk the same path dozens of times a day: Explorer, drive, archive, client, subfolder, file. FolderLeap replaces it with a hotkey and a couple of words:

```
rossi contracts   →   Clients › Rossi › Contracts
```

## Features

- Search folders and files together, with words in any order
- One or more archives: local disks, NAS, Google Drive, OneDrive, Dropbox
- Jump straight to a folder, or pick a file, inside the standard Open dialog of any program (attach a file in Outlook or Gmail, for example)
- Jump to a folder inside the standard Save dialog: the file name you are saving is never touched, and FolderLeap never presses Save
- Drag files from the results into an email or another program: always a copy, never a move
- Fast up to about one million files and folders in total: in the benchmark, a two-word search takes under 1 ms on 100,000 entries and under 10 ms on 1.3 million
- A whole system disk can be an archive: a new file costs the same whatever the size of the archive (a fraction of a millisecond besides reading its folder), and the system and temporary folders, where most changes happen and nobody searches, are proposed as left out and can be put back in Settings
- Rests while nobody is looking: with the search window closed, changed folders are only collected and read every few minutes, or the moment you press the hotkey
- Large or slow archives: the first indexing goes by levels, what it has found can be searched while it goes on, and after an interruption it continues where it stopped
- Stays up to date by itself, reading again only the folders that changed; for each archive you can choose how often everything is checked, or leave it on Automatic
- A Diagnostics page whose text can be copied and sent without any name of archive, folder or file
- Accent-insensitive and typo-tolerant
- Read-only on your archives, fully local, no telemetry
- No keyboard hook and no fake keyboard or mouse input: FolderLeap only sends window messages to the file dialog you asked it to move

## Built with

C# and .NET 10 (WinForms), with no third-party dependencies at all: no NuGet packages, not even for tests.

```
dotnet run -c Release --project tests/FolderLeap.Core.Tests    # tests (any OS)
dotnet build -c Release                                        # everything, Windows only
```

## Author

FolderLeap is designed and maintained by **Massimo Manarini**.

- Email: [info@massimomanarini.it](mailto:info@massimomanarini.it)
- LinkedIn: [linkedin.com/in/massimomanarini](https://www.linkedin.com/in/massimomanarini/)

## License

Copyright 2026 Massimo Manarini. Released under the [Apache License 2.0](LICENSE).

You may use, modify and redistribute FolderLeap, including commercially. If you redistribute it or a derivative work, you must keep the copyright notices and include the attribution in the [NOTICE](NOTICE) file.
