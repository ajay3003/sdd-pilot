# BirkNext — missing things after the 14 December 2026 round

**Status:** a list to work through after the Headless E2E proof of concept and Testflyt (head `ab292112`). Every item has a reason and, where known, where it was checked. Items are grouped by who can act on them.

Legend: 🔧 BirkNext can fix it · 👤 the product owner or IT must act · 🧩 waits on M2LB or another team · 🧪 a test run is needed · 📌 decided as out of scope for now

## 1. Not tested in a browser yet 🧪

Since the paused full run (14 Dec), no Playwright journey has run on the newest code. The other AI tool's run folder `BirkNext-wt-pwrun` is still on `fb123e00`: it must fetch `ado` and check out `ado/feature/openspec-isolated-route` first.

| Area | Journey / what to look at |
|---|---|
| Headless E2E + Testflyt | `HeadlessE2eWorkflowTests`: Neste steg, Sjekk oppsettet, Sjekk før sending (runs a real `dotnet build`, needs NuGet access), from code, from testplan cases, integration stages, «Testflyter» texts |
| Infrastructure Review | `InfrastructureReviewWorkflowTests` (first run ever) |
| Common sign-in engine | `SignInPerApiStandInTests`, the header pill, AQR known targets and «Add as target» |
| Gaps fixed 14 Dec | Opening the first search hit as a row/button against real M2LB; the Resilience «Infrastructure» layer; 24 `ToHaveURL` waits |
| Open from the last full run | Tester journey 10 («A local test environment…», the cause not found; diagnostics now logged), tester journey 6, TechnicalTestingRealM2lb (has never finished a whole run) |
| Known flaky under load | `ApiQualityReviewSimplificationTests.ContractSchemaPreparation_…` (passes alone) |

## 2. Setup the proof of concept needs before it runs for real 👤

| Item | Where |
|---|---|
| Variable group `M2lbE2eTests` with `E2E_TEST_PASSWORD` (secret) and `E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET` (secret); «Permit» on the first run | Azure DevOps › Pipelines › Library |
| ID-porten TEST variables: `IDPORTEN_TEST_CLIENT_ID`, `IDPORTEN_TEST_REDIRECT_URI`, `IDPORTEN_TEST_SCOPES` (with `openid`), secrets `IDPORTEN_TEST_CLIENT_SECRET`, `IDPORTEN_TEST_REPORTER_PID`, `E2E_INTEGRATION_CHILD_PID`; optional `IDPORTEN_TEST_ACR` | Same variable group; use the client IQR's Altinn test configuration uses |
| First «Godkjenn og send» from BirkNext (git with Git Credential Manager signed in), then «Opprett pull request» | BirkNext › Headless E2E |
| Create the pipeline from `azure-pipelines.yml`, nightly schedule, then «Pipelinen er opprettet» in BirkNext | Azure DevOps › Pipelines |
| Check «Bypass policies» is Not set/Deny for admins on M2lbE2eTests | Project settings › Repositories › Security |
| `testbruker-begrenset` in QA without access to Kode 6/7 children | QA user admin |
| testbruker01: `SkoleService:ViewReport` on the integration child and the US 51990 children | QA roles |
| A dedicated synthetic Test-Norge child for Skolenærvær (not used by any other test), its barnRegistreringId under Oppsett › Integrasjonsflyter; a TestID reporter with PRIV in TT02 | Test Data › Altinn + Oppsett |
| Approve «Skolenærvær lesing» and «Kode 6 og 7 synlighet» (shipped as Utkast) once their data and identity exist | BirkNext › Testflyter |
| First green run → import the TRX on «Resultater»; it is the only proof of sign-in, roles and variables | BirkNext › Resultater |

## 3. Headless E2E / Testflyt gaps 🔧

1. ✅ `99228d2a` (branch `fix/missing-things`): «Barneprofil» is shipped protected (felles): approve, edit and delete are refused, «Lag kopi» gives an editable copy, a missing or changed record comes back on the next read, and a person's earlier edits are kept as their own flow. ~~No protected (felles) testflyt is shipped yet; `Protected` can only be set in the store.~~
2. ✅ `dbd34ce2`: Headless E2E is in the data-reset registry (step «Headless E2E»): testflyter, history, runs and results are cleared; Oppsett and the git working folder only by a full reset. ~~Headless E2E state is not in the data-reset registry.~~
3. ✅ `c075b05e`: Testoversikt (Kjørt/Bestått/Feilet/Blokkert) and story status show «N fra testflyt» with the cases and basis in a tooltip, in the report's words; counts unchanged. ~~Testoversikt and story status count «fra testflyt» results but don't label the source; only the report's Registration does.~~
4. ✅ `118b12d9`: the badge follows the unsaved edit at once, marked «(ikke lagret)»; testflyter keep using the saved case. ~~A TT case's «Klar for generering» reflects the saved case only; an unsaved edit shows after «Lagre».~~
5. ✅ `81d0d2d7`: runtime and generator error, refusal and blocked texts say «testflyt»; golden lock files regenerated. The recorded TRX fixture and the PR title («N flyter oppdatert», not an error text) are unchanged on purpose. ~~Error texts from the e2e runtime and generator still say «flyt» (not «testflyt»), left to avoid golden-file churn.~~
6. ❌ Not possible with the evidence (documented in `e564b457`, integration design): the app's API cannot list a party's instances, Storage's instance query is not in any evidence, and child and period are only in each instance's form data. The pipeline stays the limit: integration flows run only on the nightly schedule (hand-started runs and PRs filter them out). Revisit with a captured instance query for the reporter's party. The run lock for integration flows (one run per child and month) works only inside one test process.
7. ✅ `014a11a0`: one writer, `E2eAltinnFormXml` in the runtime library (and its `lib/` copy), used by both the pack and the integration testflyt; the contract test stays. Observation: the flow and the pack put the hour fields at the top level, while `xsd/…v2_0_0_altinn.xsd` nests them under `SkolenaervaerRegistrering`; the pack checks paths against the app's live schema, the library does not. ~~The integration form XML is built by the library, not by the pack's XSD generator at runtime (a contract test keeps them in step).~~
8. ✅ wording `19b29015`: a missing dotnet (it used to throw) or an unreachable NuGet now says it is this machine, not the testflyt; GCM and variable-group texts were already clear. The needs themselves stay: «Sjekk før sending» needs dotnet and NuGet access on the tester's machine; GCM state shows «Ukjent» until the first push; BirkNext cannot see the variable group, so that check always shows «Ukjent» with the names listed.
9. ✅ wording `39455859`: the message says why no hit was opened («3 hits were shown …») and asks for the searched child's hit, not «the first». The rule stays: opening the first search hit in Sign-in per API works only when exactly one candidate is visible; otherwise the tester opens it by hand.
10. ✅ `1f1dd6ed`..`d80c7951` (branch `chore/xunit-v3`, 15 Dec): Api.Tests, Web.Tests and PlaywrightTests are on xunit.v3 4.0.4, xunit.runner.visualstudio 4.0.2 and Microsoft.NET.Test.Sdk 18.13.0 (Snapshooter.Xunit → Snapshooter.Xunit3 1.3.1, snapshots unchanged; bunit 2.7.2 unchanged). Same tests found and run as on v2: 9549 / 11915 / 130 discovered, 9574 / 11915 results (per test method identical). Parallelisation as v2 ran it is set in each project's `xunit.runner.json`. On this machine `dotnet test` cannot start the test `.exe` (policy), so the test scripts fall back to `dotnet <assembly>.dll` with the same filter and TRX (`scripts/BirkNextDotnetTest.psm1`). ~~BirkNext's own test projects (Api.Tests, Web.Tests, PlaywrightTests) are still on xUnit v2 (2.5.3); the generated tests and the e2e solution are on xunit.v3 4.0.4.~~
11. Two Web.Tests failures from earlier today's pushes (being fixed now): `RecommendedWorkflowEvidenceTests.Change_traceability_page_…` (FeatureVisibilityService not registered since 4a783e62) and `FrontendAnalysisContextSnapshotIdentityTests.IdentityForContext_FallsBackToProfileCopy…` (identity record changed with the sign-in engine).

### 3.12 Skolenærvær form XML may not match the TT02 app's schema ✅ (fixed in `fix/skn-form-xml`, 14 Dec)

**Fixed, independent of the XSD version.** The form XML now follows the data model it is given, and the testflyt checks the app's live model before sending:
- `E2eAltinnFormSchema` reads the app's form JSON schema, and also an XSD (for the test fixtures). It is the one parser for the pack and the testflyt.
- `SkolenaervaerFormMap` is the only fixed part: it maps logical fields to element names. Nesting, order, namespace and value types come from the model.
- Before Start, the integration testflyt reads the app's metadata and data model (two anonymous GETs). A missing, ambiguous or ill-fitting field, or a model that cannot be read, gives Blokkert. The reason names the field and the schema version, nothing is sent, and it never becomes Feilet.
- A new XSD version needs no BirkNext change. Only a renamed or removed element needs a one-line update of the map.
- Tested against v0.8.2, v2.0.0 altinn and v2.0.1 flat (`AIAssisted/xsd/`).
- **What TT02 uses today (note only):** the app's OpenAPI (`SkolenaervaerType`) has the hours at the root, like v2.0.1 flat.
- **Left as it is:** `AltinnContractEvolution.ProducerBoundary` lists the map's paths. A new app version may therefore be flagged as «needs review» in the contract-change review. A person accepts that change; no code change is needed.

*Original finding:*

The shared writer (`E2eAltinnFormXml`, used by both the pack and the integration testflyt) puts the hour fields at the top level, while `bufdir_barnevern_tiltak_skolenaervaer_v2_0_0_altinn.xsd` (MU's test data, `Buf.Meldingsutveksler.TestData/TestData/xsds/v3/xsd/`) nests them under `SkolenaervaerRegistrering`. Several versions exist (v0.8.2, v2.0.0, v2.0.1; `flat`, `altinn`, `m2lb` variants) across MU, M2LB (`MeldingsutvekslerReceiver/.../Skjema/`) and Terraform (`Terraform-iac-meldingsutveksler/xsd/v2`). The pack checks every path against the app's live schema before sending; the library does not.

To do: establish which model the TT02 app `buf/skolenaervaer` uses (the app's OpenAPI/model in `docs/skolenaervaer-via-altinn.json`), make the writer follow it, and give the library the same pre-send path check as the pack. Until then the integration testflyt may fail validation in TT02.

## 4. Waits on M2LB or other teams 🧩

| Item | Evidence | Effect |
|---|---|---|
| Henvisning and Handlingsplan have no API: M2LB's frontend uses `StubHenvisningService` / `StubHandlingsplanService` | M2LB frontend | Barneprofil step 5 is not generated until an API exists |
| Bufdata delivery for Skolenærvær is not implemented (confirmed by the product owner 14 Dec) | Terraform declares the delivery storage; `bufdata_principal_object_id` is empty in `qa.tfvars`; ADR-028 | The Bufdata stage shows «Ikke implementert ennå», outside the verdict |
| MU has no message-status API: only `/health*` and the Altinn webhook | `Buf.Meldingsutveksler.Service/src/ServiceHandler/*Endpoints.cs`, `Altinn/Service/AltinnHooksEndpoints.cs` | «MU mottatt» is observed through the Altinn download confirmation instead (works) |
| The M2LB receiver (MeldingsutvekslerReceiver) has no read API | M2LB `MeldingsutvekslerReceiver/src` | Shown as «Bekreftet indirekte» by the skole-api report read |
| Whether M2LB's own PR pipeline should trigger M2lbE2eTests | `.pipeline/runtests.yml` in M2LB | To agree with the developers (see the DoD user story comment) |

## 5. Decided as out of scope for now 📌

- Flows that change data in ordinary journeys (main design phase 4); integration flows that create data run nightly only.
- UI flows (browser steps) as testflyt (main design phase 5).
- k6/PTR and UI Test Automation as testflyt consumers (decision D1: each needs its own decision).
- More integration chains and broker/queue observers (integration design phases 4–5; decision 4 = APIs only).
- Infrastructure → Resilience timeouts beyond what Terraform states; Terraform imported before analyzer v7 shows platform timeouts as «not read» until the ZIP is imported again.

## 6. Smaller known gaps 🔧

- ✅ `59282ea7`: no PlaywrightTests source uses `WaitForURLAsync` any more (15 calls → `ToHaveURLAsync`); built, not run.
- ✅ `47c30df5` (branch `fix/request-burst`): the burst of repeated `e2e-plan-counts`/`availability`/`discover/last` requests. Cause: `WorkspaceProjectGuard` compared the workspace id too, and that id is null until the workspace is saved (the auto-save after an import) and null again when one projection computation could not read `current-state`. Each flip counted as «another workspace», so Manual Testing (and every page with the guard) read everything again while its first load was still running. Reproduced in bUnit (`ManualTestingRequestBurstTests`, real API services, counting handler): before 2–3× `e2e-plan-counts`, 2–3× `availability`, 3× `discover/last`, up to 12× `project` per load; after exactly 1 / 1 / 2 (technical + manual E2E). Fix: only a known, different workspace id is another workspace; a check raised before the page remembered its project waits for it; identical reads under way share one request (`InFlightReads`; nothing kept, so Oppdater/save/import read fresh). Stage switch, same-project change events and navigating back: no extra reads. The 14 Dec run log is not kept; no journey was run. ~~❓ The burst … not fixed, no evidence.~~
- ✅ `f8681150`: cause found. `PerformanceTestplansWorkflowTests` turned case 0 of the shared seeded US 52881 plan into a Performance case and never put it back. Both journeys now restore the case they change (`Fixtures/SharedPlanCaseEdits`). Built, not run. ~~`ApiReviewCheckedWorkflowTests` depends on the full-run order.~~
- ✅ `68613498`: the held-case lookup passes the source pages, so a held case names the page that signs the API in. ~~The held-case lookup in `ApiCaseDirectRunService` does not pass source pages to Sign-in per API yet.~~

## 7. Housekeeping

- Worktree `BirkNext-wt-pwrun` belongs to the other AI tool's Playwright run; remove it when that run is finished.
- Every finished job's worktree and branch is removed after its push (standing rule).
