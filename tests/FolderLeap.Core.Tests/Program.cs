using FolderLeap.Core.Tests;

// Dependency-free test runner: exit code 0 when everything passes, 1 otherwise.
// Usage: dotnet run --project tests/FolderLeap.Core.Tests [-- text-to-filter-test-names]
var runner = new TestRunner(args.Length > 0 ? args[0] : null);
AcceptanceTests.Register(runner);
NormalizerTests.Register(runner);
SearchTests.Register(runner);
CorrectionTests.Register(runner);
ValidationTests.Register(runner);
OracleTests.Register(runner);
ConfigTests.Register(runner);
SnapshotTests.Register(runner);
ScannerTests.Register(runner);
PresentationTests.Register(runner);
DialogTests.Register(runner);
DialogTests.RegisterAddressBar(runner);
CatalogTests.Register(runner);
IndexingTests.Register(runner);
UpdateTests.Register(runner);
LiveIndexTests.Register(runner);
LiveCatalogTests.Register(runner);
ExclusionTests.Register(runner);
return runner.Finish();
