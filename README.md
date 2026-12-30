<img src="docs/images/folderleap.png" width="96" alt="FolderLeap icon">

# FolderLeap

Instant folder and file search for Windows. Type two words, land in the right folder, from any app.

> **Status: early development, no release yet.** The core (search engine, scanning, saved index, background refresh) is implemented and covered by tests. The Windows app (search window, tray icon, hotkey, settings) builds and runs on Windows 11; its manual checklist has not been completed yet. Open/Save dialog integration and drag and drop are not there yet. The specification is in [docs/spec.md](docs/spec.md) and the build and test instructions in [docs/testing.md](docs/testing.md) (both in Italian).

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
