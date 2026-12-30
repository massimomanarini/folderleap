<img src="docs/images/folderleap.png" width="96" alt="FolderLeap icon">

# FolderLeap

Instant folder and file search for Windows. Type two words, land in the right folder, from any app.

> **Status: design stage.** There is no usable release yet. The full specification, with a tested reference implementation of the search engine, is in [docs/spec.md](docs/spec.md) (in Italian).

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

C# and .NET 10 (WinForms), with no third-party runtime dependencies.

## License

Copyright 2026 Massimo Manarini. Released under the [Apache License 2.0](LICENSE).

You may use, modify and redistribute FolderLeap, including commercially. If you redistribute it or a derivative work, you must keep the copyright notices and include the attribution in the [NOTICE](NOTICE) file.
