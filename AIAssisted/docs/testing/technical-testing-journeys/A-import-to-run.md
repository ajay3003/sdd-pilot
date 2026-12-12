# Journey A: Technical tester, real M2LB from import to run and report

Test: `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/TechnicalTestingRealM2lbJourneyTests.cs`
(`Technical_tester_imports_real_M2LB_discovers_plans_runs_and_reports`, one `[BrowserFact]` opt-in on
`BIRKNEXT_M2LB_MANUAL_ARCHIVE`, `BIRKNEXT_M2LB_COMPONENT_ARCHIVES`, frontend and backend URLs).
Data: the REAL `AIAssisted/testdata/M2LB.zip` + `M2LB.Common.zip`, imported through Project Sources (Prosjektkilder).
Screenshots: `%TEMP%\birknext-shots\tt-a-*.png` (or `BIRKNEXT_PLAYWRIGHT_SHOTS`). Every step asserts that no page error happened so far
(`page.PageError` collected; 0 page errors in every step that ran).

## Runner command

Final form (only this class, fresh throwaway DB, M2LB archive given by env var so the runner does NOT also run `RealM2lbManualTestingTests`):

```
# bash
export BIRKNEXT_M2LB_MANUAL_ARCHIVE='C:\Users\ajaan\source\sdd-repos\BirkNext\AIAssisted\testdata\M2LB.zip'
powershell -NoProfile -File scripts/run-workflow-tests.ps1 -NoPublish -OutDir "$TEMP\birknext-wf-A" -Classes TechnicalTestingRealM2lbJourneyTests -M2lbComponentArchives 'C:\Users\ajaan\source\sdd-repos\BirkNext\AIAssisted\testdata\M2LB.Common.zip'
```

Run 1 used the command as given in the task (`-M2lbArchive ... -M2lbComponentArchives ...`, with publish). Note: whenever `-M2lbArchive` is
passed the runner adds a `real-m2lb` run (`RealM2lbManualTestingTests`, 7 m 45 s, it FAILED in run 1 — not part of this journey, not investigated)
in the same database, which then makes M2LB "already imported" for the next class.

## Runs

| # | Time | Mode | trx outcome | Where it stopped |
|---|---|---|---|---|
| 1 | 18:14–18:56 | publish + `-M2lbArchive` | Failed (45 s) | Step 1: M2LB.zip chip not preselected (aria-pressed=false) because the extra `RealM2lbManualTestingTests` had imported M2LB first. Test fixed: the tester clicks the chip when it is not preselected (same assertion afterwards). |
| 2 | 18:56–19:10 | `-NoPublish`, env var | Failed | Step 2: Teknisk testoversikt on a multi-module project shows "Velg modulen du tester" and no next action until a module is chosen. App right, test expectation wrong. Test fixed: choose SkoleService + specification on the overview. |
| 3 | 19:11–19:33 | `-NoPublish`, env var | Failed | Steps 1–4 PASS. Step 5: `M2LB.Common – Renovate` not visible on /technical-testing/plans: the list shows 8 of 15 plans ("Vis 7 flere") and the Renovate plan is on the hidden part. App right (paging), test expectation wrong. Test fixed: run the seeded plan "Skolenærvær – API-kall ende til ende" (Fra BirkNext) that is on the first page. |
| 4 | 19:37– | `-NoPublish`, env var | **Passed** (test 9 m 29 s; run ended 19:51) | All steps PASS, 0 page errors. trx: 1 test, outcome Passed. |

trx: `%TEMP%\birknext-wf-A\results\TechnicalTestingRealM2lbJourneyTests.trx`; log: `%TEMP%\birknext-wf-A\logs\tests-TechnicalTestingRealM2lbJourneyTests.log`.

## Steps (steps 1–4 values from run 3, identical behaviour in run 4; step 5 from run 4)

### 1. Import real M2LB + M2LB.Common via Project Sources — PASS (runs 2, 3)
- Does: PUT `/api/project-sources/m2lb` pointing at a temp folder with `M2LB.zip` + `M2LB.Common.zip`; `/project-import` → "Importer fra mappe" → project M2LB chip + component chip → "Importer" → wait for `psi-done` → close.
- URL: `/project-import`
- Asserted: queue has 2 items, M2LB first, all `Imported`/`AlreadyImported`; `pi-current-application` contains M2LB.
- Observed: `M2LB.zip=Imported | M2LB.Common.zip=Imported`; current application "M2LB".
- Screenshot: `tt-a-1-import.png`

### 2. Switch workspace to Technical Testing → Teknisk testoversikt — PASS (run 3)
- Does: `nav-workspace-view` → "Technical Testing"; sidebar link `technical-testing`; choose module (SkoleService) + specification; next action; 390 px check.
- URL: `/technical-testing`
- Asserted: URL ends `/technical-testing`; workspace option checked = Technical Testing; `ttd-next-action` visible; no horizontal scroll at 390×844.
- Observed: the sidebar link existed and was used. Before choosing a module the page shows only "Velg modulen du tester" + the Skolenærvær "Kjør alle tester" card (no next action) — screenshot `tt-a-2-overview-choose-module.png`. Modul picker had 18 options: Velg modul, Alle moduler, På tvers av moduler, AutorisasjonService (6 funksjoner), CdcReplay, Frontend (11), HendelseAdapter (4), HendelseService (3), MeldingsutvekslerReceiver, PersonAdapter (2), PersonService (4), Proxy (2), RevisjonService (2), SkoleAdapter, SkoleService, TjenesteService (6), Project-level (8), M2LB.Common (ingen spesifikasjon). After SkoleService: next action "Planlegg og klargjør". At 390 px: scrollWidth 390 → no horizontal scroll.
- Screenshots: `tt-a-2-overview-choose-module.png`, `tt-a-2-overview-390.png`, `tt-a-2-overview.png`

### 3. Finn og forstå — PASS (run 3)
- Does: stage tab `discover`; open the coverage panel; read areas and coverage; read Modul; area filter api.
- URL: `/technical-testing/discover`, then `/technical-testing/discover?area=api`
- Asserted: title "Finn og forstå"; areas exactly frontend, api, integration, performance; 4 `tt-coverage`; Modul ≥ 6 real modules incl. SkoleService, AutorisasjonService, Frontend; area filter keeps the stage and shows only `api`.
- Observed: 4 areas; coverage per area: frontend "Teknologi i kilden … ingen egne kildeelementer å teste", api/integration/performance "Ingenting funnet i kilden for dette området", all "Ingen verifisert dekning ennå". Modul: the 15 M2LB entries + "M2LB.Common — ingen spesifikasjon" (component without a specification). Area filter → URL `?area=api`, areas = [api].
- Note (observation, not a failure): api/integration "Ingenting funnet i kilden" for real M2LB, which has 16 service projects and contracts per the import page. Worth a look by the owner of the technical area detection (with module SkoleService selected).
- Screenshots: `tt-a-3-discover.png`, `tt-a-3-discover-area-api.png`

### 4. Planlegg og klargjør — PASS (run 3)
- Does: Testplaner → "+ Ny testplan" (technical plan "PW TT M2LB hhmmss"); Finn og forstå with SkoleService + specification, view "Alle", first scenario → "Legg til i testplan"; plan page → "Forbered testtilfelle", title/step/expected, save, status Klar for gjennomgang → Godkjent for kjøring; readiness per area + specialist link.
- URLs: `/technical-testing/plans`, `/technical-testing/discover`, `/technical-testing/plan?draft=<id>`, `/technical-testing/plan?area=api|frontend|integration|performance`, `/api-quality-review`
- Asserted: plan created and listed; "lagt til" notice; "Testtilfellet er forberedt"; "Lagret"; status UnderReview → Accepted, "Godkjent for kjøring"; api readiness has `tt-check[data-check=binding]`, readiness ≠ ready, specialist link `api-quality-review` opens and Back returns to `plan?area=api`; every area has ≥ 1 check.
- Observed: plan "PW TT M2LB 192456" = b730f089-…; SkoleService: "Viser 192 av 198 forslag" (Teknisk view) / "Viser 198 av 198" (Alle); scenario "AC 1 · US1" (tsc-822f9626f03b5f67) → "1 scenario lagt til i «Planlagte scenarioer»". Readiness api "Ikke kontrollert" with 5 checks: target Klar (QA · https://m2lbqa.bufetat.no), binding Klar (QA knyttet til M2LB), setup / test-data (15 testdataelementer) / selection ("Ingen tekniske testtilfeller for området i testplanene") Ikke kontrollert. frontend 4 checks (links system-settings target environments, frontend-quality-review); integration 5 checks (integration-quality-review setup evidence, integration-suites); performance 4 checks (performance-test-review).
- Screenshots: `tt-a-4-scenario-added.png`, `tt-a-4-case-approved.png`, `tt-a-4-readiness-api.png`, `tt-a-4-readiness-performance.png`

### 5. Kjør: Testplaner, run, Testrapport, rounds, reload — PASS (run 4)
- Does: `/technical-testing/plans`: list plans; open a seeded plan ("Skolenærvær – API-kall ende til ende"), Testgjennomføring, first case → Feilet + comment → save; the new plan → Testgjennomføring → the approved case → Bestått → save; reload; Testrapport (HTML body + JSON download); reload report; "Start ny testrunde" → round 2 resets, round 1 read-only with its result; reload.
- URLs: `/technical-testing/plans`, `/technical-testing/plan?draft=<seeded>`, `/technical-testing/plan-execution?plan=<id>`, report via `mtx-report-link`.
- Observed in run 3: 15 technical plans ("Viser 15 av 15", first page shows 8, "Vis 7 flere"): PW TT M2LB 192456 (Klar for kjøring, 1 testtilfelle, Kjørt 0 av 1), M2LB – Ytelsestest (16, felles), US 52881 – kodemappinger via API Quality Review (13, automated AQR), US 51990 – Skoletjeneste via API Quality Review (4, automated AQR), M2LB – Universell utforming (WCAG 2.1 AA) (10, felles), Skolenærvær – API-kall ende til ende (11, Sjekkes av Integration review), M2LB – Sikkerhetstest (17, felles, Sjekkes av API review), M2LB – Renovate-regler for skolenærvær-modulene (7, Venter på svar, automated Dependency Review); filters Status Under arbeid 11 / Venter på svar 3 / Klar for kjøring 1; Opprinnelse Egne 1 / Fra BirkNext 9 / felles 5; "3 testplaner er i Manuell testing".
- Asserted: seeded plan visible and opens on `/technical-testing/plan?draft=<id>`; the new plan listed; seeded case saved as Feilet (`data-status=Failed`); the new plan's case saved as Bestått; counts contain "1 bestått" and still after reload (row `data-status=Passed`); report body contains the case title and "Bestått"; JSON `resultater` has the case = Passed; report same after reload; new round shows "0 bestått", round 1 shows the earlier-round notice and "1 bestått"; round picker still there after reload.
- Observed in run 4: environment QA bound to the import (`import:import-94416e7ddc535550`). Seeded plan "Skolenærvær – API-kall ende til ende": before "11 scenarioer · 0 bestått · 0 feilet · 0 blokkert · 11 ikke kjørt"; ran «SN-API-01 Altinn TT02: opprett instans og send inn rapporten» → Feilet; after "0 bestått · 1 feilet · 10 ikke kjørt". New plan "PW TT M2LB 194626": "1 scenario · 1 bestått · 0 feilet · 0 blokkert · 0 ikke kjørt · 1 av 1 behandlet · testtilfeller: 1 av 1 kjørt". Testrapport: "TESTRAPPORT PW TT M2LB 194626 · Testrunde 1 · Gjennomført · alle bestått · 100 % bestått · Testere local-user · Miljø Ikke oppgitt · Ingen testtilfeller feilet eller ble blokkert"; JSON `testrapport-PW-TT-M2LB-194626-2026-12-11.json`: 1 result `PW TT Kall SkoleService=Passed`. Rounds: "Testrunde 1 · 1 bestått, 0 feilet | PW runde 2 · 0 bestått, 0 feilet (nå)"; after reload round 2 kept ("1 ikke kjørt").
- Observation (not asserted): after the run, the seeded plan's row on /technical-testing/plans showed no "Kjørt x av y" chip (`mt-plan-run` text empty) although 1 case had failed; worth checking whether the plans overview picks up runs of seeded plans.
- Screenshots: `tt-a-5-plans.png`, `tt-a-5a-seeded-plan.png`, `tt-a-5a-seeded-run.png`, `tt-a-5b-new-plan-run.png`, `tt-a-5c-report.png`, `tt-a-5d-rounds.png`, `tt-a-5e-reload.png`, `tt-a-5f-plans-after.png`; failure: `tt-a-failure.png`

## Defects / observations
- Observation: seeded plan row shows no run chip after a recorded Feilet (see step 5).
- No product defect found; all three failures were wrong test expectations (fixed in the test, assertions not weakened).
- Observation: the runner's `-M2lbArchive` always adds `RealM2lbManualTestingTests` (failed in run 1, not investigated here) to the same DB.
- Observation: Finn og forstå coverage says "Ingenting funnet i kilden" for api/integration/performance on real M2LB with SkoleService chosen.

## Files changed
- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/TechnicalTestingRealM2lbJourneyTests.cs` (new, LF like most neighbours)
- `AIAssisted/docs/testing/technical-testing-journeys/A-import-to-run.md` (this report, new)
- No product code changed.

## 2026-12-12 — final hardening

**Result: PASSED** (run 2 of the final round, fresh publish with the product fixes, 7 m 24 s, 0 page errors). Run 1 failed in setup: after other
classes had imported their projects, the M2LB archive was «AlreadyImported» and did not become current; the shared `RealM2lbImport` helper now
opens it with «Vis denne pakken» when the current import is not the one named M2LB.

New and changed steps:

| Step | Asserted | Observed | Screenshot |
|---|---|---|---|
| 2 figure → work list | an overview figure link (`ttd-primary-open`, `work=`) opens `/technical-testing/discover?work=…`; `twl-total` equals the figure; at least one item | count matched; Back returns to the overview | `tt-a-2-figure-work-list.png` |
| 3 Finn og forstå, SkoleService (A-1) | the API area shows found items (`tt-found-item`); performance shows «found, not counted» instead of «Ingenting funnet» | as asserted (P8 fixed) | `tt-a-3-discover-area-api.png` |
| 5 seeded plan row | waits for `data-overview-loaded=true`; chip «Kjørt 1 av N scenarioer» and «1 feilet» (P6) | as asserted | `tt-a-5f-plans-after.png` |
| 5c Testrapport | «Testmiljø knyttet til prosjektet:», «registrert manuelt»; never «Ikke oppgitt», never «kjørt i QA» (P5) | as asserted | `tt-a-5c-report.png` |

Verification level: UI, Funksjonell, Data (reload). Real M2LB source; no environment reached (the recorded result is a manual result).
