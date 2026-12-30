<img src="docs/images/folderleap.png" width="96" alt="FolderLeap icon">

# FolderLeap

Instant folder and file search for Windows. Type two words, land in the right folder, from any app.

> **Status: early development.** The core (search engine, scanning, saved index, background refresh) is implemented and covered by tests. The Windows app (search window, tray icon, hotkey, settings) builds and runs on Windows 11; its manual checklist has not been completed yet. Open/Save dialog integration and drag and drop are implemented but not yet verified on Windows: see the [compatibility table](docs/compatibility.md). The specification is in [docs/spec.md](docs/spec.md) and the build and test instructions in [docs/testing.md](docs/testing.md) (both in Italian).

## Download

Installers and zip files are published on the [Releases page](https://github.com/massimomanarini/folderleap/releases). If that page lists no release yet, none has been published: build from source as described under [Built with](#built-with).

- **Setup** (`FolderLeap-<version>-setup.exe`): installs for the current user, no administrator rights needed.
- **Zip** (`FolderLeap-<version>-win-x64.zip`): the program alone, runs from any folder.

Requires 64-bit Windows; nothing else needs to be installed. FolderLeap has been tested on Windows 11 only: Windows 10 is expected to work but has not been tested. The files are not digitally signed, so Windows SmartScreen may warn on first run ("More info", then "Run anyway"). Each release includes SHA-256 checksums.

## The idea

If your files are organized by client, case or project, you walk the same path dozens of times a day: Explorer, drive, archive, client, subfolder, file. FolderLeap replaces it with a hotkey and a couple of words:

```
rossi contracts   →   Clients › Rossi › Contracts
```

## Planned features

- Search folders and files together, with words in any order
- One or more archives: local disks, NAS, Google Drive, OneDrive, Dropbox
- Jump straight to the folder inside Open/Save dialogs, or drag files into an email
- Accent-insensitive and typo-tolerant
- Read-only on your archives, fully local, no telemetry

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
