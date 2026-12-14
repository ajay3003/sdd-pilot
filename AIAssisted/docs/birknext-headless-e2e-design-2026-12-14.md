# Headless E2E — design (2026-12-14)

**Status:** this design is complete, but nothing has been built. Every decision below was made by the product owner in the conversation on 14 December 2026.

## 1. Purpose

BirkNext gets a new section called **Headless E2E**. It generates **headless end-to-end API tests** for M2LB from what testers already do attended, and from the source code. The generated tests run **without BirkNext**, as ordinary .NET xUnit tests in their own repository and pipeline. BirkNext then reads the results back.

### Goals

- Prove business flows end to end in QA, across service boundaries:
  - frontend API → Proxy → services → data;
  - real sign-in, real roles, real QA data.
- Run with no person present (headless), as the test account `testbruker01`, signed in hidden.
- Keep **one source of truth**: BirkNext owns the tests and regenerates them; nobody edits them by hand.
- Leave existing BirkNext unchanged. The only edits are the registrations and the entries every new page requires (section 10).

### Non-goals

- Unit or integration tests of single services with mocks. Those belong to the developers' tests (rule «no dev-test overlap»).
- UI (browser step) automation. That is a later phase; UI Test Automation already exists separately.
- Changing data in QA. The first proof of concept is **read-only**.
- Production. It is never allowed (section 8).

## 2. Decisions

| # | Topic | Decision |
|---|---|---|
| D1 | Main goal | End-to-end tests. Integration tests are the developers' job |
| D2 | Level | API end-to-end, headless |
| D3 | Identity | `testbruker01` through hidden Entra sign-in (unattended login) |
| D4 | First proof of concept | Read-only |
| D5 | Where flows come from | Both: attended **saved real calls** (AQR) and the **source code** (contracts, GraphQL schema) |
| D6 | How tests run | Not inside BirkNext. BirkNext generates them; they run with `dotnet test` |
| D7 | Format | .NET xUnit |
| D8 | Repository | Its own repo, `m2lb-e2e-tests`, in the same Azure DevOps project as BirkNext |
| D9 | Ownership | BirkNext owns the tests: regenerated, never hand-edited |
| D10 | Delivery | BirkNext commits to a **branch and opens a pull request**, never straight to `main` |
| D11 | Review | A tester reviews the diff (tests and test data) before anything is sent |
| D12 | Results | BirkNext imports the pipeline's **TRX** results |
| D13 | Test data | Read from a JSON file in the test repo, exported from BirkNext's Test Data |
| D14 | UI | Its own menu section, **Headless E2E**, next to Manual and Technical Testing; Norwegian pages |
| D15 | Agent | Not part of this design (the user chose not to cover it) |

## 3. Overview

```
┌──────────────────────── BirkNext (local app) ────────────────────────┐
│ Headless E2E section                                                │
│  Flyter ── flows from saved real calls + source code                │
│  Generer og gjennomgå ── generator → diff → «Godkjenn og send»      │
│  Resultater ── TRX file import → status per flow and step           │
│  Oppsett ── repo, branch, library version, test account, data file  │
└──────────────┬──────────────────────────────────────▲───────────────┘
               │ branch + pull request                │ TRX (pipeline artifact)
               ▼                                      │
┌──────── m2lb-e2e-tests (Azure DevOps repo) ─────────┴───────────────┐
│ tests/*.cs           generated xUnit tests (one class per flow)    │
│ testdata/qa.json     test data (exported from BirkNext)            │
│ birknext.lock.json   generator version, library version, flow ids  │
│ azure-pipelines.yml  nightly + on demand → dotnet test → TRX       │
│ references BirkNext.E2E.Runtime (NuGet, pinned version)            │
└─────────────────────────────────────────────────────────────────────┘
               ▲
               │ NuGet package (Azure Artifacts feed)
┌──────── BirkNext repo ──────────────────────────────────────────────┐
│ BirkNext.E2E.Runtime: hidden sign-in, production block, HTTP and    │
│ GraphQL client, checks, masking, TRX ids                           │
└─────────────────────────────────────────────────────────────────────┘
```

## 4. Flow model

A **flow** is an ordered list of API steps that together prove one business behaviour.

| Element | Meaning |
|---|---|
| `FlowId` | A stable BirkNext id (e.g. `hl-e2e:barneprofil`). It carries through to the test and to the TRX result |
| Name, description | Norwegian. The description says what the flow proves and what is left to the developers' tests |
| Required role | The QA role the test account needs (e.g. Hovedsaksbehandler) |
| Inputs | Named test data keys, e.g. `child.birkId` → `testdata/qa.json` |
| Steps | REST or GraphQL call: API area, method, path or document, variables, headers (never tokens) |
| Variables | A value captured from a step's response (JSON path) and used in later steps, e.g. `childId` |
| Checks per step | Status code; response shape (contract); key fields (equal, present, not empty); consistency across steps (same child) |
| Classification | `ReadOnly` (the only kind allowed in the proof of concept). Later: `ChangesData`, with cleanup |
| Origin | `SavedCall:<id>`, `Source:<snapshot>/<operation>`, or `Manual` |

Rules:
- Checks look at what matters, never at the whole response body. A response that differs from the recording but still satisfies the checks is a pass.
- Recorded concrete values (ids, dates) become variables or test data keys. The generator refuses a flow that still contains recorded personal identifiers.
- A step whose method or GraphQL operation changes data is refused while the flow is `ReadOnly`.

## 5. Pages (Norwegian, BirkNext.Ui kit only)

| Page | Contents |
|---|---|
| **Oversikt** | Status per flow from the latest imported run: Bestått / Feilet / Blokkert / Ikke kjørt, using the kit status colours. Also: the last run, what is waiting for review, and the open PR. The summary is never greener than the details |
| **Flyter** | A list of flows. Create a flow from saved real calls (choose calls in order → proposed variables and checks) or from source code (GraphQL or OpenAPI operations). Edit steps, variables, checks, role and inputs. Validation explains what blocks generation |
| **Generer og gjennomgå** | Generates into a temporary copy of the repo and shows the **diff** (tests, `testdata/qa.json`, `birknext.lock.json`). «Godkjenn og send» commits to a branch `birknext/<date>-<flow ids>` and opens a PR. It is the single review page, following the rule «change review is a separate page» |
| **Resultater** | Import TRX from a file (the pipeline artifact `headless-e2e-trx`). Shows results per flow and per step, with history. «Blokkert» (sign-in, role, QA not reachable) is kept apart from «Feilet» |
| **Oppsett** | Repo URL and target branch, library version, test account reference (never the password), test data file, read-only rule (locked on in the proof of concept), and the Azure DevOps connection used for commit/PR and artifact reading |

Setup sits above the actions on every page and results below them, following the «setup above the action» rule. Plain one-line tooltips explain non-obvious controls; a disabled button says why it is disabled. Each page has a guide section and a Feature Visibility switch, `HeadlessE2E`.

## 6. Generation

1. **Input:** the approved flows, the Test Data export and the pinned library version.
2. **Output in `m2lb-e2e-tests`:**
   ```
   tests/Flows/Barneprofil.Tests.cs       // one class per flow, one [Fact] per flow
   testdata/qa.json
   birknext.lock.json                     // generator version, library version, flow id → file, content hash
   M2lb.E2E.Tests.csproj                  // references BirkNext.E2E.Runtime (pinned)
   azure-pipelines.yml                    // generated once, then only updated by BirkNext
   ```
3. **Branches and pull requests:**
   - Branch: `birknext/headless-e2e/<yyyyMMdd-HHmm>`, one branch per «Godkjenn og send».
   - PR title: «Headless E2E: <n> flyter oppdatert (BirkNext <version>)».
   - The PR description lists, per flow, whether it was added, changed or removed, with its FlowId. It also gives the generator and library versions, any «Endret utenfor BirkNext» files, and who approved it in BirkNext.
   - If BirkNext's previous PR is still open, BirkNext updates that branch instead of opening a second PR.
4. **Markings:**
   - Every generated file starts with «Generated by BirkNext — do not edit by hand; change the flow in BirkNext».
   - Every test carries `[Trait("BirkNextFlowId", "<FlowId>")]` and one `[Trait("BirkNextStep", ...)]` per step, so TRX results map back to flows.
5. **Drift check:** before generating, BirkNext compares the repo with `birknext.lock.json`. A hand edit, recognised by its content hash, is shown in the review as «Endret utenfor BirkNext». Regeneration overwrites it only after the tester confirms.
6. **Deterministic:** the same flows and the same data always produce byte-identical files, so the diff shows only real changes.

## 7. Runtime library: `BirkNext.E2E.Runtime`

It lives in the BirkNext repo and is published as a NuGet package to the project's Azure Artifacts feed. The generated tests pin one version.

| Part | Responsibility |
|---|---|
| Sign-in | A hidden Entra sign-in as `testbruker01`, the same as BirkNext's unattended login. It asks for a fresh sign-in with `prompt=login` and `login_hint`, so Windows single sign-on is ignored. After sign-in it checks that the token's `upn` / `preferred_username` is the test account, and it gets one token per API area. It never answers or skips MFA or registration screens |
| Secrets | The password comes only from an environment variable or secret pipeline variable. It is never written to a file and never logged |
| Production block | It refuses to run when the target or any API host looks like production, using the same rule as `ApiEnvironmentSafetyPolicy` and `InfrastructureProduction`. An unknown target is treated as production |
| HTTP and GraphQL | Calls with tokens per API area, timeouts, and a correlation header. Tokens never appear in output |
| Checks | Status, shape, key fields, consistency. Failure messages name the step and the check, never a whole payload |
| Classification | A 401 without sign-in → Blokkert (sign-in). 403 or «ikke tilgang» → Blokkert (role). Connection failure → Blokkert (QA not reachable). A wrong answer → Feilet. See «Blokkert in TRX» below |
| Masking | Other people's e-mail addresses and tokens are removed from all output |

**Decision: sharing the sign-in and production logic.** It is done in two steps, so existing BirkNext does not change in the proof of concept:
1. **Proof of concept:** the library has its own implementation, written to the same rules as BirkNext's unattended login: fresh sign-in, the account check, never answering MFA, and the production rule. One shared **contract test suite** runs both implementations against the same stand-in Entra and the same production cases. A difference between the two fails the build, so they cannot drift apart unnoticed.
2. **After the proof of concept:** BirkNext switches its unattended login to the library, and the duplicate goes. That is a separate, tested change, done after the library has proven itself.

**Decision: «Blokkert» in TRX.** A blocked test is reported as **skipped with a reason**, using xUnit's dynamic skip, so it shows as «Not executed» in TRX and in the Azure DevOps Tests tab.
- The reason always starts with a fixed marker: `BLOKKERT[sign-in]`, `BLOKKERT[role]` or `BLOKKERT[qa-unreachable]`, followed by a plain sentence.
- BirkNext's TRX import maps the marker to Blokkert and the cause.
- A skipped test without the marker is shown as «Ikke kjørt».
- This way a blocked test never counts as a failure, but is never hidden either.

## 8. Safety

- **Never production:** the library fails closed (section 7), and the generator refuses targets that are not QA, TT02, test or dev.
- **Read-only in the proof of concept:** the generator refuses steps that change data, and the library refuses to send non-GET REST calls and GraphQL mutations while the flow is `ReadOnly`.
- **Secrets:** only the test account's password, held as a secret variable in the test repo's pipeline. The repo contains no passwords or tokens, and BirkNext's own pipeline gets no QA secrets.
- **Personal data:** test data is synthetic QA data (e.g. B022-0059). Reports mask other accounts.
- **Write access for BirkNext:** limited to `m2lb-e2e-tests` (branches and PRs). Policy on `main` requires a PR and a green pipeline.

## 9. Pipeline in `m2lb-e2e-tests`

```yaml
trigger: none
pr: [ main ]                      # the PR from BirkNext is checked before merge
schedules:
  - cron: "0 3 * * *"             # nightly
    branches: { include: [ main ] }
    always: true
parameters:
  - name: environment
    default: qa
steps:
  - task: UseDotNet@2
  - script: dotnet test --logger "trx;LogFileName=headless-e2e.trx"
    env:
      E2E_TEST_PASSWORD: $(testbruker01-password)   # secret variable / Key Vault
      E2E_ENVIRONMENT: ${{ parameters.environment }}
  - task: PublishTestResults@2     # Tests tab in Azure DevOps
    inputs: { testResultsFormat: VSTest, testResultsFiles: "**/*.trx" }
  - publish: $(Agent.TempDirectory)/TestResults
    artifact: headless-e2e-trx     # BirkNext imports this
```

- **Verdict:** a failed or blocked nightly run is **only reported**: in the Tests tab, and in BirkNext after import. It creates no work items. The PR check still has to pass before BirkNext's PR can be merged.
- **Agent:** outside the scope of this design (D15).

## 10. Changes to existing BirkNext

New code goes into its own folders, stores and pages. Existing code is reused as it is:

| Reused as it is | For |
|---|---|
| Saved real calls (AQR) | Source of flows (read only) |
| Source Analysis snapshots | GraphQL and OpenAPI operations for flows from code |
| Test Data catalog | Export to `testdata/qa.json` |
| TRX import (`TestExecutionImportService`, `TrxTestExecutionEvidenceProvider`) | Results |
| Target Environments, `ApiEnvironmentSafetyPolicy` | Addresses, production block |

Edits to existing files that cannot be avoided; they are additive and change no behaviour:
- DI registrations in `Program.cs` (backend and web).
- The Feature Visibility switch `HeadlessE2E`, the menu section in `NavigationCatalog`, and the guard test counts.
- The user guide (Norwegian section + how-to journey) and `DocumentationCatalog`.

New capabilities:
- **Git writing:** commit, push a branch and open a PR in one configured repo. Git Sources only reads today.
- **Results:** TRX is imported **from a file** only (the tester downloads the pipeline artifact and uploads it on «Resultater»). BirkNext reads no pipeline artifacts.

## 11. First proof of concept: «Barneprofil» (read-only)

The child profile page in M2LB (`BarnProfilePage`) uses five services: Person, Tjeneste, Hendelse, Henvisning and Handlingsplan.

| Step | Call | Checks |
|---|---|---|
| 1 | PersonService: look up a child by BirkId (`child.birkId` = B022-0059) | Exactly one hit; capture `childId` |
| 2 | PersonService: child profile (`childId`) | Same child; required fields present |
| 3 | TjenesteService: the child's services | Answers; refers to the same child |
| 4 | HendelseService: the child's events | Answers; same child |
| 5 | Henvisning / Handlingsplan | Answers; same child |

Done when:
- the generated test runs green in the test repo's pipeline;
- its TRX result shows up in BirkNext as Bestått per step;
- a deliberately missing role shows up as Blokkert (role), not Feilet.

## 12. Prerequisites before the proof of concept

1. Unattended sign-in works on AVD (fix `ae911e9e`). The user validates it there.
2. `testbruker01` has a role in QA that can read B022-0059's profile (role and unit).
3. The repo `m2lb-e2e-tests` exists, and BirkNext has write access limited to branches and PRs.
4. An Azure Artifacts feed for `BirkNext.E2E.Runtime`.
5. The secret variable for the test account's password in the test repo's pipeline.

## 13. Risks

| Risk | Mitigation |
|---|---|
| Entra blocks the hidden sign-in where the pipeline runs (Conditional Access) | The library's diagnostics name the cause («Entra asked about», «Stopped», request id). The decision is outside BirkNext |
| The test account's role differs from the tester's | Required role per flow; a 403 is Blokkert (role), not Feilet |
| QA data changes (the child is gone or moved) | Test data in JSON, not in code; a check failure names the input key |
| Hand edits in the generated repo | Drift check against `birknext.lock.json` (section 6) |
| Duplicated sign-in logic drifts | One shared implementation (section 7, open point) |
| M2LB changes its API | Regenerate from the new source; the diff shows what changed |

## 14. Phases

1. **Proof of concept:** runtime library, one hand-approved flow («Barneprofil»), generator, repo and pipeline, TRX import. The pages are minimal: Flyter (read), Generer og gjennomgå, Resultater.
2. **Flows from attended work:** saved real calls → a proposed flow with variables and checks; the full Flyter page.
3. **Flows from code:** operations from GraphQL and OpenAPI; the Oversikt page; history.
4. **Changing data:** `ChangesData` flows with dedicated test children and cleanup. This needs its own decision.
5. **Optional:** UI flows (browser steps) using the same model.

## 15. Decided points (formerly open)

| # | Point | Decision |
|---|---|---|
| 1 | Shared sign-in and production code | The library gets its own implementation, kept in step with BirkNext's by a shared contract test suite. BirkNext moves to the library only after the proof of concept (section 7) |
| 2 | Blokkert in TRX | Skipped with a reason, marked `BLOKKERT[cause]` (section 7) |
| 3 | Failed nightly runs | Only reported; no work items (section 9) |
| 4 | TRX import | From a file only (section 10) |
| 5 | Branch and PR naming | `birknext/headless-e2e/<yyyyMMdd-HHmm>`, PR «Headless E2E: <n> flyter oppdatert (BirkNext <version>)» (section 6) |

No open points remain in this design. The prerequisites in section 12 still apply.
