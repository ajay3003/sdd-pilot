# M03 – Manuell integrasjonstest (Altinn → MU → MM → SkoleService → Skolenærvær) — 2026-12-03

A human-authored manual integration test plan for M2LB, created in BirkNext through the manual plan workflow and kept permanently. This report
covers what was created, how, where it is, how it is protected, what was verified, and what remains before it can be executed.

Statuses: **CREATED**, **VERIFIED**, **NOT TESTED**, **BLOCKED**.

## 1. Summary

| Question | Answer |
|---|---|
| Created in BirkNext? | **CREATED** — in the dev database `birknext` (and in every BirkNext installation that imports M2LB) |
| Plan name | «M03 – Manuell integrasjonstest» · subtitle «Altinn → MU → MM → SkoleService → Skolenærvær» |
| Plan id (dev database) | `06283c62-061d-44ee-9db6-ab056ce6b757` · definition key `m03-manuell-integrasjonstest` |
| Where | Manual Testing → Testplaner (first in the list, marked 🔒 «Beskyttet»); Testoversikt → «Testplaner (hele prosjektet)» |
| Groups | 5 |
| Cases | 9 (MT-01 … MT-09), 8 × P1, 1 × P2 |
| Estimated effort | 405 min = 6 t 45 min for the cases, + 45 min start-up and summary = 7,5 t for a limited first test round (not full M03 acceptance) |
| Status | Draft / under preparation; no case approved, ready or executed |

## 2. Project identity

- Application: **M2LB** (application key `m2lb`). The plan attaches to an import whose recorded application is `m2lb` (archive «M2LB*.zip») **or**
  whose source contains all six M2LB services (SkoleService, AutorisasjonService, MeldingsutvekslerReceiver, PersonService, HendelseService,
  TjenesteService) — so a renamed archive is still recognised (`a25372b0`).
- Dev database `birknext`: project `import:import-bbc3ec2b1fe08251` (archive sha256 `bbc3ec2b…`).
- Source verification and browser verification also used the newer archive `AIAssisted/testdata/M2LB.zip` (sha256 `98c4c23c…`).

## 3. Creation method

The plan content is the approved text from the request, stored in the repository as
`backend/BirkNext.Api/Services/TestPlanning/PermanentPlans/m03-manuell-integrasjonstest.json` (embedded in the backend). BirkNext creates the plan
**once per installation**, the first time the M2LB plans are read (Testplaner or Testoversikt), through the same service calls as
«Testplaner → Ny testplan → Helt tom testplan»: an empty plan → its five test groups → nine hand-written cases («+ Nytt testtilfelle») → the case
content in one normal save. No scenario discovery, suggested plan, E2E generator, developer-test review or imported scenario identity is used; every
case is a hand-written case (`Source.Kind = Manual`). A plan that already exists is never changed by the definition; only cases it never had are
added (a case a tester removed stays removed).

## 4. Groups and cases

Source scenarios are «Kildegrunnlag» links (d = direct, p = partial). «MeldingsutvekslerReceiver» = `MeldingsutvekslerReceiver/specs/001-meldingsutveksler-receiver`,
«SkoleService» = `SkoleService/specs/001-skoleservice`, «Frontend» = `Frontend/specs/008…011-school-*`, «specs» = `specs/005-school-report-read-api`,
«RevisjonService» = `RevisjonService/specs/001-revisjonstjenesten-m01`. Requirement ids belong to those specifications.

**1. Mottak og visning av gyldig rapport** (Ende-til-ende, Funksjonell)

| ID | Title | Priority | Estimate | Steps | Source scenarios | Requirements |
|---|---|---|---|---|---|---|
| MT-01 | Gyldig skolenærværsrapport gjennom hele kjeden | P1 | 90 min | 6 | MeldingsutvekslerReceiver US1 AC1 (d); SkoleService US1 AC1 (p) | FR-007, FR-012, FR-014, FR-001, FR-002, FR-005 |
| MT-02 | Mottatt rapport vises riktig i Skolenærvær | P1 | 45 min | 5 | Frontend US1 AC2 (p), US2 AC1 (d), US4 AC2 (d), US1 AC1 (p); specs US4 AC1 (p), US6 AC1 (p) | FR-003, FR-005, FR-002 |

**2. Duplikater og korrigeringer** (Integrasjon, Funksjonell)

| ID | Title | Priority | Estimate | Steps | Source scenarios | Requirements |
|---|---|---|---|---|---|---|
| MT-03 | Duplikatrapport gir ikke dobbeltregistrering | P1 | 35 min | 4 | MeldingsutvekslerReceiver US3 AC6 (d); SkoleService US1 AC9 (d), US5 AC6 (p) | FR-018, FR-020 |
| MT-04 | Korrigering av tidligere skolenærværsrapport | P1 | 45 min | 4 | SkoleService US5 AC1 (d); specs US1 AC4 (p) | FR-019, FR-020, FR-004 |

**3. Validering og ukjent barn** (Integrasjon, Funksjonell)

| ID | Title | Priority | Estimate | Steps | Source scenarios | Requirements |
|---|---|---|---|---|---|---|
| MT-05 | Ugyldig XML avvises | P1 | 35 min | 4 | MeldingsutvekslerReceiver US2 AC1 (d) | FR-009, FR-018, FR-019a |
| MT-06 | Rapport mottas for barn som ikke finnes i Person | P1 | 45 min | 5 | SkoleService US4 AC1 (d) | FR-006, FR-002 (SkoleService), FR-006 (specs) |
| MT-07 | Tilbakeholdt rapport behandles når barnet blir registrert | P2 | 35 min | 4 | SkoleService US4 AC2 (d) | FR-006 |

**4. Sikkerhet og tilgang** (Ende-til-ende, Blandet)

| ID | Title | Priority | Estimate | Steps | Source scenarios | Requirements |
|---|---|---|---|---|---|---|
| MT-08 | Tilgangskontroll for beskyttet barn | P1 | 45 min | 5 | SkoleService US2 AC2 (d), AC3 (d); specs US4 AC3 (d), AC5 (d); Frontend US1 AC5 (p); RevisjonService US1 AC1 (p) | FR-008, FR-010, FR-012, FR-003, FR-002 |

**5. Kvittering og sporbarhet** (Ende-til-ende, Funksjonell)

| ID | Title | Priority | Estimate | Steps | Source scenarios | Requirements |
|---|---|---|---|---|---|---|
| MT-09 | Kvittering og sporbarhet gjennom meldingskjeden | P1 | 30 min | 5 | MeldingsutvekslerReceiver US1 AC2 (d), US4 AC1 (d), US1 AC5 (p) | FR-026, FR-019a, FR-020, FR-022a, FR-023, FR-045 |

Recommended execution order (in the plan description; the tester may change it): MT-01, MT-02, MT-09, MT-03, MT-04, MT-05, MT-06, MT-08, MT-07.

Every case holds: purpose, preconditions, numbered steps each with an expected result, a final expected result, test data («Testdata
(beskrivelse)»), evidence («Slik ser du resultatet»), estimate, priority, test level and scenario type, «Manuell». The important notes from the
request are kept: MT-05 records when Altinn rejects the message before MM (MM validation not exercised); MT-06 separates an unknown child from a
Person outage.

## 5. Readiness and what is missing before execution

**CREATED, not ready.** Every case states the same open hindrance («Hindring»): *the shared test environment (Altinn, MU, MM, SkoleService,
Person, Skolenærvær), approved test data and available support teams are not confirmed yet.* No case is approved, ready or executed, and no case
was marked Passed or Ready automatically. Before the M03 test day:

- confirm the environments and the access to message status and logs (MU, MM, SkoleService);
- register the test data in BirkNext (known test child, valid report, reporting period, approved reporter, duplicate/correction/invalid-XML/
  unknown-child/protected-child fixtures, authorised and unauthorised users) and link it to the cases;
- confirm the people (manual tester, MU/MM technical contact, SkoleService contact, test leader, Person contact);
- review each case and approve it («Godkjenn»).

## 6. Protection (permanent plan)

**VERIFIED** (backend tests and the browser journey):

- Delete and archive are refused by the backend (409 `plan-permanent`, «Denne testplanen er beskyttet og kan ikke slettes.»); the UI does not offer them.
- «Reset everything + also remove manual test plans» keeps permanent plans with their revisions, runs and attachments (all other plans are
  removed, after the backup). Ordinary resets keep all plans anyway.
- A new M2LB import, under any archive name, lists the same plan; no second M03 is ever created; a copy of M03 is an ordinary plan.
- The plan definition lives in the repository: if a database is lost entirely, the plan is recreated from it (the tester's edits and run
  history are then lost — they live in the database and its backups).
- Content stays editable: case texts, fields, priority, estimate, comments, structure, new cases, review, requirement links, attachments,
  execution, plan name and description.

## 7. Kildegrunnlag and source changes

Each case shows its source scenarios and requirements under «Kildegrunnlag»; the scenarios count as covered in Testoversikt. Links are
resolved against the current specification every time the plans are read (by the start of the expected result, then by number). A scenario
changed in a new M2LB version is flagged («Endret i kilden — må gjennomgås», old and new text side by side) and blocks approval until a tester
clicks «Bekreft»; a scenario that can only be guessed by number is «Usikker kobling» and does not count; a removed scenario is shown as missing.

## 8. Saved-field verification

**VERIFIED** on the dev database by reading the plan back through the normal read endpoint and comparing every field with the definition
(name, description, groups and order, MT ids and order, titles, purposes, priorities, estimates, steps, expected result per step, preconditions,
test data, evidence, test kind, not ready, not approved, hand-written source): **no differences**. Reading the plans again created nothing and
changed nothing. After the 2026-12-03 layout update: 9/9 cases with the test data field and test level; 9/9 cases with source links
(25 scenario links, all exact; 32 requirement links). No execution record exists.

## 9. Browser verification

**VERIFIED** — journey `M03_permanent_manual_plan_is_in_Testplaner_after_import_complete_editable_and_cannot_be_archived` on the real M2LB archive
`98c4c23c…` in an isolated host: two «Beskyttet» plans in Testplaner; M03 with 5 groups and 9 cases, MT-01 with 6 steps, estimate «6 t 45 min»; an
estimate edit saved and kept after reload (95 min, total 410); archive and delete refused through the real API; the Azure DevOps export preview
holds the 9 cases; no horizontal overflow at 390 px; 0 problems.

## 10. Existing data preserved

No existing plan, case, execution, translation, snapshot or discovery record was changed or removed. The plan was added beside the existing plans.
The layout update of the live plan changed only cases still exactly as BirkNext wrote them (none had been edited by a tester).

## 11. Tests

| Run | Result |
|---|---|
| Backend, focused (test planning, reset, translation, migration, runs) | 317 passed, 3 skipped, 0 failed |
| Frontend, focused (Manual Testing, plans, overview, translation) | 1 366 passed, 1 skipped, 0 failed |
| Browser journey (real M2LB `98c4c23c…`) | 5 of 5 passed |

Full backend suite (run in five memory-guarded parts, 2026-12-03): **7 912 passed, 101 skipped, 2 failed → fixed**. The two failures were guards that this round had to update: the multipart-endpoint allow-list now names the plan-attachments endpoint (test evidence, never source), and the translator-factory checks look inside the Norwegian pass-through; rerun 36/36 passed. Skips are browser/environment tests without their settings. Full frontend suite (BirkNext.Web.Tests, memory-guarded, 2026-12-03): **10 251 passed, 2 skipped, 0 failed**.

## 12. Limitations

- The BirkNext instance used for the 15:02 screenshots (import `98c4c23c…`, component «Tiltak 2») is not on this machine: every database on the
  local Postgres was searched — none holds that import's source snapshot (only the isolated browser-test database does), and the packaged app's
  data folder was last used 19 November. That instance receives the later changes (fields, source links, attachments, marking) when it runs
  `992c3115` or later, plus the one-time layout update. **BLOCKED** until it is identified.
- Execution prerequisites (environments, test data, teams) are not confirmed — the plan is not executable yet.
- A rejected delete or archive attempt is answered, not written to an audit log.
- Protection does not cover physical loss of every copy of the database; the repository definition restores the plan's content, not its history.

## 13. Commits

`bc1c4aec` (permanent plans, M03/Admin, protection) · `a25372b0` (recognised by content, one plan per definition) · `44b6a522` (Admin known
deviations) · `992c3115` (Kildegrunnlag, source-change review, attachments, Norwegian originals, priority, rename, «Beskyttet»).
