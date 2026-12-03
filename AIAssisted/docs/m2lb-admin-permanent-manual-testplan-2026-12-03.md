# M2LB – Admin – Manuell funksjons- og tilgangstest — permanent, protected manual test plan (2026-12-03)

Statuses: **CREATED**, **VERIFIED**, **NEEDS CLARIFICATION**, **NOT TESTED**, **BLOCKED**.

## 1. Summary

| Question | Answer |
|---|---|
| Created in BirkNext? | **CREATED** — dev database `birknext`, and in every BirkNext installation that imports M2LB |
| Plan name / id | «M2LB – Admin – Manuell funksjons- og tilgangstest» · `59cd0690-9541-45bb-a383-ad900e55098a` (dev database) · definition key `m2lb-admin-manuell-tilgangstest` |
| In Testplaner? | Yes — first in the list, marked 🔒 «Beskyttet»; also first in Testoversikt → «Testplaner (hele prosjektet)» |
| Groups / cases | 7 groups, 24 cases (ADM-01 … ADM-24), all fully populated |
| Priorities | 16 × P1, 8 × P2 |
| Backend deletion protection | **VERIFIED** — delete and archive refused (409 `plan-permanent`) |
| Survives Reset Data | **VERIFIED** — every reset keeps it, also «Reset everything + remove manual test plans» |
| Survives M2LB reimport | **VERIFIED** — any later M2LB import (any archive name) lists the same plan, never a second one |
| Testers can edit and execute | Yes — every case field, structure, review, links, attachments, execution |
| Source gaps | 12 cases carry «Kjent avvik» (decided 2026-12-03: known deviations, not open questions) |

## 2. Project identity

Application M2LB (`m2lb`), recognised by its recorded application or by its six service folders. Dev database: project
`import:import-bbc3ec2b1fe08251` (archive `bbc3ec2b…`). Source verification: archive `AIAssisted/testdata/M2LB.zip` (sha256 `98c4c23c…`, 2026-12-03);
the Admin and AutorisasjonService admin code is identical in both archives.

## 3. Creation method

The approved content is stored as `backend/BirkNext.Api/Services/TestPlanning/PermanentPlans/m2lb-admin-manuell-tilgangstest.json` and created once
per installation through the manual plan services (empty plan → 7 groups → 24 hand-written cases → content in one normal save → review). Not
generated from Finn og forstå, discovered or suggested scenarios, E2E candidates, developer tests or imported scenario identities; no artificial
links to discovered scenario ids. Idempotent by its definition key (not by its name): an existing plan is reused, never recreated; only cases it
never had are added; tester edits, review decisions and history are never overwritten.

## 4. Protection implementation

Reused/extended the plan model (no new protection subsystem): `TestPlanDraft.PermanentKey` (server-owned; no API sets or clears it).

| Requirement | Implementation | Status |
|---|---|---|
| Ordinary, API and UI delete blocked | `DeleteAsync` refuses before the name check; lifecycle change refused (409 «Denne testplanen er beskyttet og kan ikke slettes.»); UI offers no delete/archive | VERIFIED (unit + browser) |
| Bulk delete | No bulk delete exists in BirkNext | VERIFIED (none) |
| Archive cannot bypass | Archive refused for a permanent plan; delete requires archive first | VERIFIED |
| Reset Data | Ordinary resets keep all plans; «Reset everything + remove manual test plans» keeps permanent plans with revisions, snapshots, runs and attachments (others removed after the backup) | VERIFIED |
| Source reimport / version change | One plan per definition; every matching import lists it; source links follow the current specification | VERIFIED |
| Background cleanup | No job deletes plans | VERIFIED (code audit) |
| Upgrades | Definition embedded in the backend; plan rows untouched by migrations | VERIFIED (migration added this round left plans intact) |
| Duplicate creation | Idempotent by definition key | VERIFIED |
| Normal user cannot disable protection | No endpoint touches `PermanentKey` | VERIFIED (code audit) |
| Plan stays editable, cases can be added, history kept | Same rules as any plan | VERIFIED |
| Audit of a rejected delete | Rejection answered, not written to an audit log | NOT IMPLEMENTED |
| Physical loss of every database copy | Definition in the repository restores the content, not history | Boundary (documented) |

## 5. Groups, cases and Kildegrunnlag

All source links are in `Frontend/specs/005-access-admin-panel/spec.md` (d = direct, p = partial).

**1. Navigasjon og tilgang** (Ende-til-ende, Blandet)

| ID | Title | Priority | Steps | Source scenarios | Requirements | Known deviation |
|---|---|---|---|---|---|---|
| ADM-01 | Administrator ser riktige Admin-sider | P1 | 4 | US1 AC1 (d) | FR-001 | — |
| ADM-02 | Uautorisert bruker nektes Admin-tilgang | P1 | 4 | US1 AC2 (p) | FR-001 | — |
| ADM-03 | Endrede rettigheter får faktisk effekt | P1 | 5 | — | — | — |

**2. Operasjonskatalog** (Ende-til-ende, Funksjonell)

| ID | Title | Priority | Steps | Source scenarios | Requirements | Known deviation |
|---|---|---|---|---|---|---|
| ADM-04 | Vise og filtrere operasjoner | P2 | 4 | US2 AC1 (p), AC2 (p), AC7 (d) | FR-006 | — |
| ADM-05 | Klassifisere operasjon | P1 | 5 | US2 AC3 (p), AC6 (p) | FR-007 | yes |
| ADM-06 | Deaktivere operasjon | P1 | 5 | US2 AC5 (p) | FR-008 | yes |
| ADM-07 | Operasjonshistorikk | P2 | 4 | US2 AC6 (d) | FR-010 | yes |

**3. Generelle roller** (Ende-til-ende, Funksjonell)

| ID | Title | Priority | Steps | Source scenarios | Requirements | Known deviation |
|---|---|---|---|---|---|---|
| ADM-08 | Opprette og redigere generell rolle | P1 | 4 | US3 AC1 (d) | FR-011, FR-038 | — |
| ADM-09 | Validering av rolleopplysninger | P2 | 3 | US3 AC2 (d), AC3 (d) | FR-012 | yes |
| ADM-10 | Tildele og fjerne operasjoner fra rolle | P1 | 5 | — | FR-038 | — |
| ADM-11 | Tildele rolle og verifisere tilgang | P1 | 4 | US3 AC6 (p) | FR-014 | yes |
| ADM-12 | Trekke tilbake rolle og tilgang | P1 | 5 | US3 AC7 (p) | FR-015 | — |
| ADM-13 | Beskyttet ADMIN-rolle | P1 | 5 | — | — | yes |

**4. Barnespesifikke roller** (Ende-til-ende, Funksjonell)

| ID | Title | Priority | Steps | Source scenarios | Requirements | Known deviation |
|---|---|---|---|---|---|---|
| ADM-14 | Opprette og endre barnespesifikk rolle | P2 | 4 | US4 AC6 (p) | — | — |
| ADM-15 | Aktivere nødtilgangsflagg | P1 | 5 | US4 AC2 (d), AC1 (p) | FR-018, FR-021 | — |
| ADM-16 | Avbryte endring av nødtilgangsflagg | P2 | 4 | US4 AC3 (d) | FR-018 | yes |

**5. Brukertilgang** (Ende-til-ende, Funksjonell)

| ID | Title | Priority | Steps | Source scenarios | Requirements | Known deviation |
|---|---|---|---|---|---|---|
| ADM-17 | Søke etter bruker | P1 | 5 | US5 AC1 (p), AC2 (d), AC3 (d) | FR-023, FR-024 | — |
| ADM-18 | Administrere brukerroller og barnerelasjoner | P1 | 5 | US5 AC5 (p) | FR-014, FR-027 | — |
| ADM-19 | Hindre uautoriserte egenendringer | P1 | 4 | US5 AC4 (d) | FR-025 | yes |

**6. Nødtilgang** (Ende-til-ende, Funksjonell)

| ID | Title | Priority | Steps | Source scenarios | Requirements | Known deviation |
|---|---|---|---|---|---|---|
| ADM-20 | Gjennomgå nødtilgang | P1 | 5 | US6 AC3 (d), AC4 (p), AC1 (p) | FR-029, FR-028 | yes |
| ADM-21 | Tilbakekalle aktiv nødtilgang | P1 | 5 | US6 AC5 (d) | FR-030, FR-031 | yes |
| ADM-22 | Gjennomgå utløpt nødtilgang | P2 | 4 | US6 AC6 (p) | FR-028 | — |

**7. Revisjonslogg** (Ende-til-ende, Funksjonell)

| ID | Title | Priority | Steps | Source scenarios | Requirements | Known deviation |
|---|---|---|---|---|---|---|
| ADM-23 | Søke og filtrere revisjonslogg | P2 | 4 | US7 AC1 (p), AC2 (d), AC3 (d) | FR-033, FR-032 | yes |
| ADM-24 | Kontrollere sporbarhet ved endringer | P2 | 4 | US7 AC4 (p) | FR-034 | yes |

Every case holds: stable id («Fast test-ID»), Norwegian title, purpose, priority, preconditions (with dependencies), test data («Testdata
(beskrivelse)»), numbered steps each with an expected result, a final expected result, evidence, test level and scenario type, the shared hindrance
(not ready), and — where relevant — «Kildeverifisering» and «Kjent avvik» under «Kommentarer». All start as Manual, draft, not executed; none was
marked Ready or Passed.

## 6. Source verification

Checked against the M2LB source (`Frontend/src/M2LB.Frontend.Web/Modules/Admin`, `AutorisasjonService`): navigation (six sections plus
«Plattformversjoner»), operation-based authorization (UI gate + server policies; no token 401, without the operation GraphQL `AUTH_NOT_AUTHORIZED`),
rights refresh (F5 or ≤ 5 min), operation catalogue, general and child-specific roles, the ADMIN role guard (`ROLE_PROTECTED`), user access and the
self-assignment rule (`SELF_ASSIGNMENT_FORBIDDEN`), emergency access and the audit log. Distinguished per case: specified behaviour (spec 005/006),
implemented behaviour (file references in «Kildeverifisering»), automated-test evidence (backend enforcement and ADMIN protection covered by
integration tests; the frontend admin tests run against mocks), and manual verification required (all cases).

## 7. Known deviations (decided 2026-12-03: expected result stays the wanted behaviour)

| Case | What the source does instead | Fixed by |
|---|---|---|
| ADM-05 | Classification justification is neither sent nor stored | Frontend + AutorisasjonService |
| ADM-06 | No impact information; a deactivated operation still grants access through existing roles | AutorisasjonService + Frontend |
| ADM-07 | History shows no actor and no justification | Frontend + AutorisasjonService |
| ADM-09 | Empty name: no message; duplicate name: technical error (no `DUPLICATE_NAME`) | Frontend + AutorisasjonService |
| ADM-11 | «Organisasjonsenhet (valgfritt)» is in practice required | Frontend + AutorisasjonService |
| ADM-13 | ADMIN role not marked protected in the UI, English rejection text; revoking an ADMIN assignment not blocked | Frontend; security owner for revocation |
| ADM-16 | Deactivating the emergency flag has no confirmation | Frontend |
| ADM-19 | Self-revocation via API and changing operations of a role one holds are not blocked | AutorisasjonService after security review |
| ADM-20 | Review (who, when, note) not shown after saving; «Bruker» column empty | Frontend |
| ADM-21 | Revocation reason neither sent nor stored | Frontend + AutorisasjonService |
| ADM-23 | Action filter ignored, «Til dato» excludes the day, «Neste side» always disabled, first load probably fails (page 0 vs 1) — deviates from spec 005 FR-032 | AutorisasjonService + Frontend |
| ADM-24 | Actor and entity empty in the audit log | Frontend |

ADM-03 needs no deviation (its expected result matches the refresh rule). No case is «Må avklares» any more (**NEEDS CLARIFICATION: none**).
Cases without specification coverage: ADM-03 and ADM-13 (none), ADM-10 (generic FR-038 only), ADM-02's URL/API steps (design note only).

## 8. Test data requirements

Environment: M2LB Admin frontend in QA, AutorisasjonService, the user-directory integration, relevant services, audit-log access. Users A–E
(administrator, without Admin, ordinary business user, with and without child-specific rights) — approved existing accounts. Fixtures: test
operations, test roles, test users, test child references, active and expired emergency access entries, existing audit events. No production
access is changed; shared-QA changes are coordinated with the service owners; the real ADMIN role is never deleted or damaged.

## 9. Persistence verification

**VERIFIED** on the dev database by reading the plan back through the normal read endpoint and comparing every field with the definition: no
differences; a second read created and changed nothing. After the layout update and the first source resolution: 24/24 cases with the test data
field and test level, 22 with comments, 21 cases with source links (32 scenario links, all exact), 28 requirement links, 0 links needing review,
no execution records. The live plan's 13 «Må avklares» cases were moved to «Under vurdering» through the normal review endpoint, with the decision as
the recorded reason, after confirming the plan was unedited.

## 10. Reset / reimport / delete protection tests

| Test | Status |
|---|---|
| `Explicit_removal_keeps_a_permanent_plan_with_its_revisions_and_runs` (reset everything + remove plans) | VERIFIED |
| `M03_follows_M2LB_to_a_newer_import_keeps_tester_edits_and_is_never_created_for_another_application` | VERIFIED |
| `M2LB_is_recognised_by_its_content_whatever_the_archive_is_called_and_keeps_one_plan_per_definition` | VERIFIED |
| `M03_cannot_be_archived_or_deleted_and_a_copy_of_it_is_an_ordinary_plan` | VERIFIED |
| `The_Admin_plan_is_created_beside_M03_with_seven_groups_24_cases_and_the_source_gaps_as_known_deviations` | VERIFIED |
| `A_permanent_plan_only_gains_cases_it_never_had_and_keeps_tester_edits_and_removals` | VERIFIED |
| `A_changed_source_scenario_is_flagged_blocks_approval_until_confirmed_and_an_unrecognisable_one_stops_counting` | VERIFIED |
| Visible after restart | VERIFIED (dev backend restarted three times; plans unchanged) |
| Execution history preserved | VERIFIED through the reset test (runs kept); no execution recorded on the live plan |

## 11. Browser verification

**VERIFIED** — real M2LB `98c4c23c…`, isolated host: both protected plans in Testplaner; the Admin plan with 7 groups, ADM-01…ADM-24 in order, 16 P1 /
8 P2, 12 known deviations, every case hand-written, not ready, an expected result on every step; archive and delete of both plans refused through the
real API; no horizontal overflow at 390 px.

## 12. Changes made (commits)

`bc1c4aec` permanent plans, M03 + Admin, backend protection · `a25372b0` recognised by content, one plan per definition · `44b6a522` known
deviations · `992c3115` Kildegrunnlag with source-change review, screenshots, Norwegian originals, comments and test data fields, priority and rename,
«Beskyttet» marking.

## 13. Limitations

- The BirkNext instance used for the 15:02 screenshots (import `98c4c23c…`, component «Tiltak 2») is not on this machine's Postgres: no database
  there holds that import's source snapshot. Its plans are updated when that instance runs `992c3115` or later (plus the one-time layout update).
  **BLOCKED** until that instance is identified.
- A rejected delete/archive attempt is not written to an audit log.
- The 12 deviations are in M2LB, not BirkNext: the cases will fail until M2LB is fixed.
- Full backend suite (run in five memory-guarded parts, 2026-12-03): **7 912 passed, 101 skipped, 2 failed → fixed**. The two failures were guards that this round had to update: the multipart-endpoint allow-list now names the plan-attachments endpoint (test evidence, never source), and the translator-factory checks look inside the Norwegian pass-through; rerun 36/36 passed. Skips are browser/environment tests without their settings.
- Full frontend suite (BirkNext.Web.Tests, memory-guarded, 2026-12-03): **10 251 passed, 2 skipped, 0 failed**.
