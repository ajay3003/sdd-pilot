# Journey test data

Small, synthetic files that the Playwright journey tests read. Each file is committed with the code, contains no secrets, tokens,
real hostnames or environment values, and is never copied from the real M2LB ZIPs (content derived from `M2LB.zip` is built at
runtime in a temp folder by the tests that need it). Tests find this folder by walking up from the working directory
(`Fixtures/JourneyTestData.cs`, or `BIRKNEXT_JOURNEY_TESTDATA`); a missing file fails the test with its name.

## dependency-review/

Used by `ToolTabsStandInTests.Dependency_Review_SBOM_deployed_evidence_and_inventory_journeys_end_in_stored_health_results`.

| File | What it is | How it was made |
|------|------------|-----------------|
| `personservice-api.packages.lock.json` | NuGet lock file (v1, `net11.0`) of a synthetic PersonService API: Azure.Identity 1.21.0, Azure.Messaging.ServiceBus 7.21.0, HotChocolate.AspNetCore 16.8.1, M2LB.Common 6.3.0, Microsoft.EntityFrameworkCore.SqlServer 11.0.0, WolverineFx 6.67.1 and the transitive Azure.Core 1.47.1 (7 packages). | Written by hand from the package names and versions M2LB's csproj files declare; the content hashes are placeholders. Used for **Review SBOM → Validate only**: a health review of NuGet packages would send their names to nuget.org and OSV, so the test never runs one on this file. |
| `personservice-image.build.cdx.json` | CycloneDX 1.5 SBOM of the synthetic container image `m2lb/personservice` at build `build-2026.12.10`: 7 Azure Linux rpm components (glibc 2.38-10.azl3, openssl-libs 3.3.3-2.azl3, icu 72.1.0.3-1.azl3, krb5 1.21.3-2.azl3, tzdata 2025b-1.azl3, ca-certificates-base 3.0.0-8.azl3, libgcc 13.2.0-7.azl3). | Written by hand; the components are the kind of packages M2LB's base image `mcr.microsoft.com/dotnet/aspnet:11.0-azurelinux3.0-distroless-extra` carries. rpm components are not looked up in any registry, so the health review stays on the machine. |
| `personservice-image.deployed-qa.cdx.json` | The same image as deployed to QA (`qa-2026.12.08`): openssl-libs is older (3.3.2-1.azl3) and curl-libs 8.11.1-3.azl3 is extra (8 components). | Copied from the build SBOM and changed by hand so the Deployed evidence comparison has a version difference and an extra package. |

The deployed-capture step uses no file: its Blazor boot manifest (`PersonService.Web.wasm`, `MudBlazor.wasm`,
`System.Text.Json.wasm`) is served by an in-test stand-in site on `localhost`.

## iqr-message-verification/

Used by `IqrLocalVerificationTests.Runtime_message_verification_reads_the_local_stand_in_labels_it_and_stores_delivered_and_rejected_verdicts`.
`scripts/run-workflow-tests.ps1` points the isolated API at this file (`BirkNext__LocalMessageTelemetryFile`, read only in Local Tester Mode)
when that class is part of the run; every other run keeps the Azure Log Analytics provider.

| File | What it is | How it was made |
|------|------------|-----------------|
| `message-telemetry.json` | Synthetic **local stand-in** events for two MU message ids: `…8d01` with an MM outcome `Mottatt` (attempt 1, receipt `Sendt`) and a Skoletjenesten intake answer `Mottatt`; `…8d02` with an MM outcome `Avvist (UGYLDIG_TIMEVERDI)` and a Skoletjenesten answer `Avvist` with Aarsakskode `UGYLDIG_TIMEVERDI`. Times are relative (`ageMinutes` before the read), so the observation window applies the same way on every run. | Written by hand from the field names of MM's documented `MeldingUtfall` event and Skoletjenesten's intake log line (the shape `LogAnalyticsSkoleNaervaerMessageTelemetry` reads). Not copied from any environment; proves nothing about MM or Skoletjenesten. |

## iqr-prepare-test/

Used by `IqrLocalVerificationTests.A_contract_fault_gives_an_IQR_finding_that_is_prepared_into_a_technical_testplan_whose_case_links_back_to_that_run`
(uploaded in Target Environment › Integrations as the contracts of a test-owned Event Hub integration).

| File | What it is | How it was made |
|------|------------|-----------------|
| `person-cdc.producer.schema.json` | JSON Schema of a synthetic BIRK Person CDC event (complete Debezium envelope `before`/`after`/`source`/`op`; `after` has PersonId, Fornavn, Etternavn). | Written by hand. |
| `person-cdc.consumer.schema.json` | What a synthetic consumer requires: `after.PersonId` and `after.Fodselsnummer` — a field the producer does not define, so IQR's `contract-incompatible` rule reports REQUIRED_FIELD_MISSING. | Written by hand: a deliberate, realistic contract fault. |

## story-status/

Used by `StoryStatusRealM2lbTests` (Testoversikt «Brukerhistorier» after a new import, on both boards). Only the build script is committed: the two
ZIPs are cut from the **real** `M2LB.zip`, so they are written to the git-ignored `AIAssisted/testdata/story-status/` and stay on this machine.

| File | What it is | How it was made |
|------|------------|-----------------|
| `story-status/build-storystatus-zips.ps1` (committed) | Rerunnable PowerShell script that builds both ZIPs from `AIAssisted/testdata/M2LB.zip` (`-Source`, `-OutDir` to override). | Written by hand. Each file keeps its line endings; the output files are replaced on every run. |
| `../story-status/M2LB-storystatus-v1.zip` (local, ~110 KB) | A small cut of M2LB.zip with the same root layout and application identity (imported as `M2LB.zip`, no root .sln): the root README/CLAUDE/.gitignore/.order/nuget.config, `Frontend/specs/002-child-search-profile` and `009-school-overview-page`, `Proxy/specs/001-proxy-initial-setup` and the source `Proxy/src/M2LB.Proxy.Api` (59 files). The stories keep their real, mixed task status. | `build-storystatus-zips.ps1` |
| `../story-status/M2LB-storystatus-v2.zip` (local, ~110 KB) | The next version of the same cut: in 009 every open task tagged `[US1]` or `[US4]` is ticked (US1 and US4 become «US-oppgaver fullført») and a new «User Story 6 - Print the overview» with one scenario and one open task is added; in Proxy 001 the open `[US1]` task T012 and the Phase 2 task it depends on (T006) are ticked (US1 becomes «US-oppgaver fullført», not «venter på avhengighet») and a new «User Story 4 - Operator reloads the routes» is added. | `build-storystatus-zips.ps1` |

Run: `scripts\run-workflow-tests.ps1 -M2lbArchive AIAssisted\testdata\story-status\M2LB-storystatus-v1.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip -Classes StoryStatusRealM2lbTests`
(the test finds v2 next to v1, and fails naming the build script when either is missing).
