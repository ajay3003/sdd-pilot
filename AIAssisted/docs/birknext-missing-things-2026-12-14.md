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

1. No protected (felles) testflyt is shipped yet; `Protected` can only be set in the store.
2. Headless E2E state is not in the data-reset registry.
3. Testoversikt and story status count «fra testflyt» results but don't label the source; only the report's Registration does.
4. A TT case's «Klar for generering» reflects the saved case only; an unsaved edit shows after «Lagre».
5. Error texts from the e2e runtime and generator still say «flyt» (not «testflyt»), left to avoid golden-file churn.
6. The run lock for integration flows (one run per child and month) works only inside one test process; across runs the nightly schedule is the limit.
7. The integration form XML is built by the library, not by the pack's XSD generator at runtime (a contract test keeps them in step).
8. «Sjekk før sending» needs dotnet and NuGet access on the tester's machine; GCM state shows «Ukjent» until the first push; BirkNext cannot see the variable group, so that check always shows «Ukjent» with the names listed.
9. Opening the first search hit in Sign-in per API works only when exactly one candidate is visible; otherwise the tester opens it by hand.
10. BirkNext's own test projects (Api.Tests, Web.Tests, PlaywrightTests) are still on xUnit v2 (2.5.3); the generated tests and the e2e solution are on xunit.v3 4.0.4.
11. Two Web.Tests failures from earlier today's pushes (being fixed now): `RecommendedWorkflowEvidenceTests.Change_traceability_page_…` (FeatureVisibilityService not registered since 4a783e62) and `FrontendAnalysisContextSnapshotIdentityTests.IdentityForContext_FallsBackToProfileCopy…` (identity record changed with the sign-in engine).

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

- Playwright: other classes may still use `WaitForURLAsync` after non-click navigation; a burst of repeated `e2e-plan-counts`/`availability`/`discover/last` requests (seen 11:46:51 in a run) was not investigated.
- `ApiReviewCheckedWorkflowTests` depends on the full-run order (passes in the full run, fails in some mixed orders).
- The held-case lookup in `ApiCaseDirectRunService` does not pass source pages to Sign-in per API yet.

## 7. Housekeeping

- Worktree `BirkNext-wt-pwrun` belongs to the other AI tool's Playwright run; remove it when that run is finished.
- Every finished job's worktree and branch is removed after its push (standing rule).
