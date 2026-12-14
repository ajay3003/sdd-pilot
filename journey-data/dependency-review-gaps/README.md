# dependency-review-gaps

Used by `DependencyReviewGapsWorkflowTests` (Playwright, Dependency Review › Build & supply chain) and `DependencyReviewGapsTests`
(BirkNext.Api.Tests). Both link `DependencyReviewGapsSource.cs` from this folder and build the ZIP **in memory at test time**: nothing is
written here or to `AIAssisted/testdata`, and nothing in it comes from M2LB.zip.

| File | What it is | How it was made |
|------|------------|-----------------|
| `DependencyReviewGapsSource.cs` (committed) | The builder: a synthetic multi-module .NET source. `Files(family, lockFile, ignoreEntries)` gives path → content, `Zip(...)` the archive. | Written by hand from the shapes a test lead found in an M2LB story (2026-12-14). |

What the synthetic source holds (`{family}` is `M2LB` in the unit tests and the test's unique project name in the journey, so `{family}.Common`
is an own, private package):

- `{family}.Common` at three exact versions inside one source: 6.6.0 in 4 projects, 6.3.0 in PersonService (2), 6.2.0 in MeldingsutvekslerReceiver (2).
- `Api/src/{family}.Api/packages.lock.json` (when `lockFile`): resolves the vulnerable indirect `System.Text.Encodings.Web 4.5.0` and the private
  indirect `{family}.Common.Logging`. Only one of eight projects has a lock file, so indirect packages are «partly checked». Without it:
  «Indirect packages not checked: no lock file in source».
- An override reference: `Microsoft.Bcl.Cryptography 11.0.1` in the Aspire AppHost with a comment saying it raises what `Aspire.Hosting.SqlServer`
  brings in; `Microsoft.CodeAnalysis.Common 5.12.0` next to `WireMock.Net` in the Proxy integration test project.
- `NoWarn NU1608` in `{family}.Proxy.Integration` (test project) and `NoWarn NU1903;CS1591` in `{family}.PersonService.Api` (production);
  `TreatWarningsAsErrors` on in the root `Directory.Build.props`.
- `.vulnerable-packages-ignore` with (`ignoreEntries`) or without an entry for `GHSA-ghhp-997w-qr28`, and a `.trivyignore` with comments only.

Run: `scripts\run-workflow-tests.ps1 -Classes DependencyReviewGapsWorkflowTests` (no M2LB archive needed).
