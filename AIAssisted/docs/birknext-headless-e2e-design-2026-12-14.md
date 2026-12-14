# Headless E2E — design (2026-12-14)

**Status:** the proof of concept is **complete** (phases 1–3 and the fool-proofing, branch `feature/headless-e2e-poc`, 2026-12-14) and tested against stand-ins only. It has not run against M2LB QA or Azure DevOps yet: that waits on the prerequisites in section 12. Phases 4–5 are out of scope for the proof of concept. Every decision below was made by the product owner in the conversation on 14 December 2026.

**Implementation note (2026-12-14).**
- *Built:* the runtime library `BirkNext.E2E.Runtime` (`AIAssisted/e2e/`), the generator (xUnit v3 tests, `testdata/qa.json`, `birknext.lock.json` with a SHA-256 per file, `azure-pipelines.yml`, the library copied into `lib/`), the drift check, BirkNext's backend (settings, Git writing with the machine's own git, TRX import and mapping, prerequisites) and the Norwegian pages Oversikt, Flyter, Generer og gjennomgå, Resultater and Oppsett, with the Feature Visibility switch `HeadlessE2E`, the user guide and the how-to journey 23.
- *Tested with stand-ins:* golden files, drift (also in `lib/`), TRX mapping including `BLOKKERT[...]`, the production block in BirkNext and in the library, the sign-in contract suite, and Git writing against a local bare repository whose `main` refuses pushes. No real environment was called.
- *Test packages (2026-12-14, latest stable on nuget.org):* the generated project and BirkNext.E2E.GoldenCompile use **xunit.v3 4.0.4**, **xunit.runner.visualstudio 4.0.2** and **Microsoft.NET.Test.Sdk 18.13.0**; `birknext.lock.json` records them under `testPackages`. The e2e solution's own tests moved from xUnit v2 (2.5.3) to xunit.v3 4.0.4. The 3.x/4.0 release notes change nothing the generated code uses (`Assert.Skip`, `TestContext.Current`, its `TestOutputHelper`); the pipeline keeps SDK 8.x and `dotnet test --logger trx` (VSTest). A TRX written by the 4.0.4 runner's own writer for the golden Barneprofil test (no password, so blocked before any call) maps to Blokkert (Innlogging); that writer puts the test output in `TextMessages`, so the import now reads the step lines there as well as in `StdOut`. On this machine a policy blocks starting the test `.exe`, so xunit.v3 tests run as `dotnet <assembly>.dll` (VSTest's `dotnet test` cannot start them here); the pipeline agent is not affected.
- *Phase 2 (2026-12-14, branch `feature/headless-e2e-p2`, stand-ins only):* **saved real calls → a proposed flow.** `HeadlessE2eFlowProposer` (generator) turns the ordered saved calls of the QA environment on Oppsett into a draft: a value from an earlier answer reused later becomes a variable (step + JSON path, and where it is used); values the tester typed are bound to Test Data keys (`child.birkId` → `{testdata:qa-testbarn/anand-ordinaert/birkId}` = B022-0059) or, when not found, an unbound `verdi.N` that blocks approval («Velg Test Data for …»); checks are status, no GraphQL errors, non-empty capture lists, same entity in later steps and the response shape (present / is array), never a recorded value as a literal. Mutations, subscriptions, PUT/PATCH/DELETE, REST POST, calls without a document and calls that failed when saved are refused with the reason (the phase-1 read-only rule; GraphQL queries sent as POST are reads); headers, cookies, tokens and secret-looking query parameters never enter the flow; a step that still carries a token or e-mail is refused. Golden files: `Golden/FromSavedCalls` (flow `hl-e2e:barn-og-tjenester`). **Flows are stored** in the Headless E2E state with source (saved calls / source code / manual), approval and the approved content hash; any edit makes the flow «Utkast» again. **Utdatert:** a newer saved call of the same request (`SameRequestKey`) with another operation fingerprint (method, path template, query names, GraphQL document without literals) makes the flow Utdatert; approving it again accepts the newest call. **Only approved flows are generated;** the others are listed under «Ikke generert». **Barneprofil is a seeded flow** (seed source `headless-e2e-flows`, approved as shipped, editable and deletable, Restore missing / Reset to default keep the flows a person made). **Resultater** maps every flow (the phase-1 TRX mapping is unchanged; a flow not in the file is «Ikke kjørt», never green), and each flow shows its last result. **Flyter page:** `HeadlessE2eFlowsPanel` (kit only: Checkbox, ReorderList, Table, Select, Tag, SeedTag, ActionBar with the reason a button is disabled). API: `GET saved-calls`, `POST flows/propose`, `PUT flows/{id}`, `POST flows/{id}/approve`, `DELETE flows/{id}`, `GET test-data-options`. Tests: generator 43, Runtime 51, Api.Tests HeadlessE2E 104, Web bUnit 22 plus the guards; the Playwright journey (second test in `HeadlessE2eWorkflowTests`: stand-in saved calls, real backend edit/approve of the seeded flow, reset at the end) is built but not run. Not done in phase 2: a «Manuell» flow editor (the origin exists, nothing creates it yet) and refreshing a flow's steps from a newer call without approval.
- *Proof of concept complete (2026-12-14, branch `feature/headless-e2e-poc`, stand-ins only).* **Flows from code (phase 3):** `HeadlessE2eSourceCatalog` reads the newest Source Analysis snapshot (GraphQL schema root fields with arguments and scalar result fields, the frontend's GraphQL operations, OpenAPI operations, and each page's API uses: injected service → `/api/x`, as `ApiSignInSourcePages`); `HeadlessE2eCodeProposer` turns a page's calls (in order, an id returned by one feeding the next) or chosen operations into a draft marked «Forslag fra kode» (or «Manuell» when made by hand) with steps, Test Data bound by argument name, and checks; mutations and changing REST methods are refused with the reason. **Gaps closed:** the Manuell flow (chosen operations, then «Endre flyt»: expected answer, identity and added checks per step; an expected value comes from Test Data or an earlier step, never typed); «Oppdater fra nyeste kall» shows the old and new operation per step and makes the flow an Utkast with the change in its notes, and an Utdatert flow is never approved silently. **Expected refusals:** `E2eExpect` Denied (403/404 or a given status → Bestått; otherwise Feilet with expected vs actual, distinct from Blokkert), NotFoundOrEmpty (negative lookups with Test Data `negative-verdier`: 404 or empty passes, 5xx fails), HiddenOrDenied plus the check `AbsentOrMasked` (Kode 6/7: the field is absent or masked for K1/K2 for an identity without access; the value is never printed). Seeded «Kode 6 og 7 synlighet» (Utkast). **Identities:** testbruker01 (`E2E_TEST_PASSWORD`) and named identities such as testbruker-begrenset (`E2E_TEST_PASSWORD_<NAME>`), chosen per step, mapped by the pipeline, «mangler» on Oppsett until set up and proven by a run. **Fool-proof:** «Neste steg» on Oversikt (setup → flow → approve → send → pipeline → results; «Pipelinen er opprettet»), flows per source with history (made, approved, sent with the PR link, results imported), «Sjekk oppsettet» (git, GCM only when it can be read without prompting, the repository address, Test Data, the variable names), the check before «Godkjenn og send» bound to the preview (approved flows only, Test Data bound, `HeadlessE2eSecretScan` of the output, the lock file consistent, a `dotnet build` of the generated repository), and errors that link to the place in Azure DevOps (variable group, pipelines, repository settings). Only Barneprofil is approved on delivery; the other seeds start as Utkast so approval checks their Test Data. Integration flow stage evidence: see the integration design, section 12.
- *Waiting on prerequisites (section 12):* the first push to M2lbE2eTests (git/GCM sign-in on this machine), the variable group with the secret, the pipeline created from `azure-pipelines.yml`, and the first green run, which is the only thing that confirms the role and the sign-in.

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
| D8 | Repository | Its own repo, **M2lbE2eTests** (https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests, target branch `main`; both editable on Oppsett) |
| D9 | Ownership | BirkNext owns the tests: regenerated, never hand-edited |
| D10 | Delivery | BirkNext commits and pushes a **branch** with the machine's own git (Git Credential Manager, no PAT), never to `main` and never forced. The pull request is opened by the tester from a **prefilled Azure DevOps link** («Opprett pull request»), with a copyable title and description |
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
│  Oppsett ── repo, branch, variable group, test account, QA target   │
└──────────────┬──────────────────────────────────────▲───────────────┘
               │ git push of a branch; PR via link     │ TRX (pipeline artifact)
               ▼                                      │
┌──────── M2lbE2eTests (Azure DevOps repo) ───────────┴───────────────┐
│ tests/*.cs           generated xUnit tests (one class per flow)    │
│ testdata/qa.json     test data (exported from BirkNext)            │
│ birknext.lock.json   generator version, library version, flow ids  │
│ azure-pipelines.yml  nightly + on demand → dotnet test → TRX       │
│ lib/BirkNext.E2E.Runtime  copy of the library (hash in the lock)   │
└─────────────────────────────────────────────────────────────────────┘
               ▲
               │ copied as source by the generator (no feed)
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
2. **Output in `M2lbE2eTests`:**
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

It lives in the BirkNext repo (`AIAssisted/e2e/BirkNext.E2E.Runtime`). **There is no NuGet feed in the proof of concept:** the generator copies the library's source into `M2lbE2eTests/lib/BirkNext.E2E.Runtime`, and the tests reference it as a project. `birknext.lock.json` holds a SHA-256 for every generated and copied file, so the drift check also catches a hand edit in `lib/`. In the review the library is its own group, collapsed.

| Part | Responsibility |
|---|---|
| Sign-in | A hidden Entra sign-in as `testbruker01`, the same as BirkNext's unattended login. It asks for a fresh sign-in with `prompt=login` and `login_hint`, so Windows single sign-on is ignored. After sign-in it checks that the token's `upn` / `preferred_username` is the test account, and it gets one token per API area. It never answers or skips MFA or registration screens |
| Secrets | The password comes only from the environment variable `E2E_TEST_PASSWORD`, mapped from the secret in the Library variable group. It is never written to a file and never logged, and never in code, `qa.json` or the lock file |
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
- **Secrets:** only the test account's password, held as the secret `E2E_TEST_PASSWORD` in the Library variable group `M2lbE2eTests`. The repo contains no passwords or tokens, and BirkNext's own pipeline gets no QA secrets. BirkNext itself never reads, stores or logs a credential: git signs in through Git Credential Manager.
- **Personal data:** test data is synthetic QA data (e.g. B022-0059). Reports mask other accounts.
- **Write access for BirkNext:** the tester's own git access to `M2lbE2eTests`; BirkNext only pushes `birknext/headless-e2e/...` branches (never `main`, never forced, no deleting refs). Policy on `main` requires a PR and a green pipeline; a refused push to `main` is shown as «main er beskyttet – riktig».

## 9. Pipeline in `M2lbE2eTests`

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
variables:
  - group: M2lbE2eTests            # Library variable group with the secret E2E_TEST_PASSWORD
steps:
  - task: UseDotNet@2
  - script: dotnet test --logger "trx;LogFileName=headless-e2e.trx"
    env:
      E2E_TEST_PASSWORD: $(E2E_TEST_PASSWORD)   # a secret is not passed on by itself; mapped here only
      E2E_ENVIRONMENT: ${{ parameters.environment }}
  - task: PublishTestResults@2     # Tests tab in Azure DevOps
    inputs: { testResultsFormat: VSTest, testResultsFiles: "**/*.trx" }
  - publish: $(Agent.TempDirectory)/TestResults
    artifact: headless-e2e-trx     # BirkNext imports this
```

- **Verdict:** a failed or blocked nightly run is **only reported**: in the Tests tab, and in BirkNext after import. It creates no work items. The PR check still has to pass before BirkNext's PR can be merged.
- **Secret:** the variable group `M2lbE2eTests` (Pipelines › Library) holds `E2E_TEST_PASSWORD` as a secret, and the pipeline must be given access to the group. The group name is a setting on Oppsett (default «M2lbE2eTests»). BirkNext shows the prerequisite as «Ikke bekreftet» until an imported TRX shows that the sign-in ran.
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
- **Git writing:** BirkNext clones/fetches the configured repo into its own working folder under `App_Data/headless-e2e/`, writes the files on a branch, shows the diff, and on «Godkjenn og send» commits and pushes **only the branch** with the machine's own git. Sign-in is git's own (Git Credential Manager); there is **no PAT** and BirkNext never reads, stores or logs a credential. It never pushes to `main` and never forces; hooks are off in the working folder. An earlier branch that is not merged yet is updated instead of making a second PR. The PR is opened from the button «Opprett pull request» (`…/pullrequestcreate?sourceRef=<branch>&targetRef=main`), with the title «Headless E2E: <n> flyter oppdatert (BirkNext <version>)» and the description to copy. The repository's access is «Ikke bekreftet» until the first push, then «Bekreftet (første push <date>)». Errors are plain: «Logg inn med git én gang på denne maskinen», «main er beskyttet – riktig». Git Sources only reads, as before.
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
2. `testbruker01` has a role in QA that can read B022-0059's profile («M2LB Ajaybarn Anand», barnRegistreringId 04cc7cef-923b-39a9-c5cc-e9b681bef83a). Status: **«Bekreftet av bruker (manuelt)»** — it is verified only by the first green run.
3. The repo `M2lbE2eTests` exists. Status: **«Opprettet – tilgang ikke bekreftet»** until the first push from BirkNext (git with Git Credential Manager on this machine; no PAT).
4. ~~An Azure Artifacts feed~~ — not needed: the library is copied as source into `lib/` (section 7).
5. The Library variable group `M2lbE2eTests` with the secret `E2E_TEST_PASSWORD` (Pipelines › Library), and the pipeline has access to the group. Status: «Ikke bekreftet» until an imported TRX shows the sign-in ran.
6. A pipeline created from the generated `azure-pipelines.yml`, and branch policy on `main` (PR + green pipeline).

BirkNext's Oversikt shows these rows; a row is never greener than what BirkNext itself saw.

## 13. Risks

| Risk | Mitigation |
|---|---|
| Entra blocks the hidden sign-in where the pipeline runs (Conditional Access) | The library's diagnostics name the cause («Entra asked about», «Stopped», request id). The decision is outside BirkNext |
| The test account's role differs from the tester's | Required role per flow; a 403 is Blokkert (role), not Feilet |
| QA data changes (the child is gone or moved) | Test data in JSON, not in code; a check failure names the input key |
| Hand edits in the generated repo | Drift check against `birknext.lock.json` (section 6) |
| Duplicated sign-in logic drifts | Shared contract test suite now; one shared implementation after the proof of concept (section 7) |
| M2LB changes its API | Regenerate from the new source; the diff shows what changed |

## 14. Phases

1. **Proof of concept:** runtime library, one hand-approved flow («Barneprofil»), generator, repo and pipeline, TRX import. The pages are minimal: Flyter (read), Generer og gjennomgå, Resultater.
2. **Flows from attended work:** saved real calls → a proposed flow with variables and checks; the full Flyter page. *Built 2026-12-14 (see the implementation note).*
3. **Flows from code:** operations from GraphQL and OpenAPI; the Oversikt page; history. *Built 2026-12-14 with the fool-proofing; the proof of concept is complete (see the implementation note).*
4. **Changing data:** `ChangesData` flows with dedicated test children and cleanup. This needs its own decision. *Out of scope for the proof of concept.*
5. **Optional:** UI flows (browser steps) using the same model. *Out of scope for the proof of concept.*

## 15. Decided points (formerly open)

| # | Point | Decision |
|---|---|---|
| 1 | Shared sign-in and production code | The library gets its own implementation, kept in step with BirkNext's by a shared contract test suite. BirkNext moves to the library only after the proof of concept (section 7) |
| 2 | Blokkert in TRX | Skipped with a reason, marked `BLOKKERT[cause]` (section 7) |
| 3 | Failed nightly runs | Only reported; no work items (section 9) |
| 4 | TRX import | From a file only (section 10) |
| 5 | Branch and PR naming | `birknext/headless-e2e/<yyyyMMdd-HHmm>`, PR «Headless E2E: <n> flyter oppdatert (BirkNext <version>)» (section 6) |
| 6 | Library delivery | Copied as source into `M2lbE2eTests/lib`, no feed (PoC). The lock holds a SHA-256 per file; the drift check covers `lib/` (section 7) |
| 7 | Git access | No PAT: push with local git/GCM, PR opened from a prefilled link (section 10) |

No open points remain in this design. The prerequisites in section 12 still apply.

## 16. Testflyt (2026-12-14, branch `feature/testflyt`)

The pages say **testflyt/testflyter** (never a bare «flyt»), the same way Manual Testing says «testplan/testplaner».

### Decisions

- **D1 — a testflyt is the only input to test automation.** The generator reads only approved testflyter. Headless E2E uses them now. k6/Performance Test Review and UI automation may use them later, each by its own decision; nothing is built for them yet. Testplans stay the specification: they say what is tested and get the results back «fra testflyt».
- **D2 — a testflyt is not a testplan.** It has its own type (`HeadlessE2eFlowRecord`), its own page (Headless E2E › Testflyter), its own approval («Godkjent for kjøring») and its own lock entry. A testplan case is never turned into a testflyt; a testflyt *step* refers to a case.

### What a testflyt adds to a case

A step can refer to a Technical Testing case (`HeadlessE2eDraftCase`: plan id and name, case id, stable id such as US51990-01, title, content hash, bindings). The call, Test Data and checks come from the case's technical block (`tech.operation`, `tech.graphql-query`, `tech.graphql-variables`, `tech.api-changes`, `tech.api-expect`; mapping in `shared/TestflowCases.cs`). The testflyt adds only what a single case cannot say: order, variables between steps, identity per step and the tester's extra checks.

- **«Klar for generering»** per case (picker, and on the case in Teknisk testing): Klar for generering / Klar med begrensninger / Ikke klar, with the missing reasons in plain Norwegian (manuelt testtilfelle, mangler kall, mangler api-expect, endrer data, Test Data ikke koblet …). Never greener than the details: a limit is said, never hidden.
- **`api-expect` words added:** `status = 403 (forventet nektet)`, `ikke 5xx` (anything under 500 passes) and `felt fraværende: <path>` (runtime `E2eExpectKind.NotServerError`, `E2eCheckKind.Absent`). Time, header and text checks are not carried into a testflyt.
- **Outdated by the case.** The step keeps the case's content hash. When the case changes, is moved to another testplan or to Manual Testing, is removed («Fjernet») or deleted, the testflyt is **Utdatert** with the reason per step. «Oppdater fra testtilfellet» shows a diff and returns the testflyt to Utkast; it is never approved silently. When the cases cannot be read (no project), a case-referenced testflyt is never shown as Godkjent.
- **Links both ways.** The case shows «Brukt i testflyt: <navn>, steg n»; the testflyt shows «Dekker: US51990-01 …» with a link to the case.
- **Results back.** After a TRX import each referenced case gets an execution event with origin `Testflow` («fra testflyt», basis = testflyt, step, run). Never greener (a flow without step results gives only Bestått or Blokkert); never overwriting a manual result: both are kept, newest first, with source. Testoversikt and story status read the same events.
- **Lock and generated code.** `birknext.lock.json` records the referenced case ids and content hashes per testflyt (`cases`); the generated test keeps a header line per step (`// Steg n = testtilfelle X (testplan «P», innhold <hash>)`). Golden folder `FromTestplanCases`.
- **Seeding.** Same model as testplans: the shared seed engine, editable and deletable; protected testflyter are read-only with «Lag kopi»; one «Fra BirkNext» badge (kit `SeedTag`, `Shared` for felles); «Tilbakestill til BirkNext-versjonen» per testflyt. A testflyt leaves the repository only through generation, where the diff says «flyt fjernet».
- **Menu and visibility.** The tab keeps its route (`/headless-e2e/flows`) and is relabelled «Testflyter»; Headless E2E's existing Feature Visibility switch covers it, because Headless E2E is the only consumer under D1. A new switch would only matter when a second consumer (k6, UI automation) is decided.

The user guide chapter «Slik lager du automatiserte headless-tester» (`/user-guide#headless-e2e-slik`) is the step-by-step version; every Headless E2E tab and «Neste steg» links into it.

## Follow-up: missing things fixed (14 December 2026, branch `fix/missing-things`)

- **3.1 Protected «Barneprofil».** `HeadlessE2eFlowSeeds.ProtectedSeeds` marks «Barneprofil» as the protected («felles») base flow of the M2lbE2eTests pipeline, the same rule as a protected testplan (`PermanentTestPlans`): seeded by the shared seed engine (`headless-e2e-flows`), approved as shipped, read-only (edit, approve, refresh and delete are refused with «Lag kopi»), added back whenever it is missing (also after «Reset to default»), and brought up to BirkNext's shipped content on every read. An installation that had «Barneprofil» before it was protected: unchanged → it becomes the protected one; changed by a person → their version is kept as «Barneprofil (egen versjon)» (an Utkast, never approved silently) and BirkNext's is added.
- **3.2 Data reset.** Headless E2E is in the data-reset registry (`LocalDataResetCoordinator`, step «Headless E2E», `HeadlessE2eRepositoryWriter.ClearForLocalDataResetAsync`). By the same rules as the other areas, every reset removes the project content like the UI automation flows: testflyter, their history, the imported results, the project the testflyter read and the waiting preview. BirkNext's own testflyter come back as missing seeds the next time they are read, «Barneprofil» as protected. Oppsett (repository, branch, variable group, test account, QA environment, integration child and reporter, identities, pipeline, first push, the last send) and the git working folder `App_Data/headless-e2e/repository` are settings: «Reset project data, keep settings» keeps them, like Git Sources and their clones; the other scopes remove them. Nothing in the remote repository or Azure DevOps is touched.
- **3.3 Source label.** `OverviewCase` carries the latest result's `ExecutedOrigin` and `ExecutedBasis`. Testoversikt (the result figures Kjørt, Bestått, Feilet, Blokkert in Teknisk testoversikt) and the story status rows (both boards) show a kit `Tag` «N fra testflyt»; its tooltip lists each case with `PlanReportBuilder.TestflowRegistration` — the same words as the report's «Registrering» («fra testflyt · Fra testflyt «Barneprofil», steg 2, kjøring …»). Only cases whose latest result is Bestått, Feilet or Blokkert are labelled, and the counts are unchanged, so the label is never greener than the details.
- **3.4 Live readiness.** On a case in Teknisk testing, `TestflowCaseStatus` takes `Live`: while the editor has unsaved changes, the page passes `TestflowCases.Of(caseId, title, form.ToEdits(saved))` — exactly what «Lagre» would store — and the readiness is `TestflowCases.Readiness` of it, the same mapping the server uses, marked «(ikke lagret)» (with `data-unsaved`). Without unsaved changes the saved readiness from the server is shown; «Brukt i testflyt» is always the saved fact. Computed from the parameters on each render, never toggled by events, so it follows typing without flicker.
- **3.5 «testflyt» in messages.** The runtime (`E2eRunner`, `E2eSafety`, `E2eSession`, `E2eIntegration*`) and the generator (`HeadlessE2eGenerator` refusals, `HeadlessE2eFlowProposer`, `HeadlessE2eCodeProposer`, the lock-file instruction «Headless E2E › Testflyter») say «testflyt», not «flyt», in every error, refusal and blocked text. The golden lock files are regenerated (only the runtime source hashes changed). Unchanged on purpose: the recorded xunit.v3 4.0.4 TRX fixture keeps the old step text it was written with, and the pull-request title («N flyter oppdatert») is not an error text.
- **3.6 Run lock across processes: not possible with the evidence.** The app's API cannot list a party's instances, the Storage instance query is not in any evidence, and the child and period are only inside each instance's form data; see the integration design (`E2eRunLock`). The pipeline stays the limit: integration flows run only on the nightly schedule. The `E2eRunLock` comment now says so (it wrongly said a run started by hand could overlap; such runs filter integration flows out).
- **3.7 One form XML writer.** `E2eAltinnFormXml` (runtime library, so also in `lib/`) writes the Altinn form for both the Skolenærvær pack and the integration testflyt; see the integration design. The contract test in `HeadlessE2eIntegrationTests` stays; `E2eAltinnFormXmlTests` pins schema order, nesting and unqualified children. Observation, not changed: the flow and the pack both put the hour fields at the top level (`AntallTimerEtterPlanen`), while `xsd/bufdir_barnevern_tiltak_skolenaervaer_v2_0_0_altinn.xsd` nests them under `SkolenaervaerRegistrering`; the pack checks every path against the app's live schema before sending, the library does not.
