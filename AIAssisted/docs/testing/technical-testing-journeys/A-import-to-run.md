# Journey A: Technical tester, real M2LB from import to run and report

Test: `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/TechnicalTestingRealM2lbJourneyTests.cs`
(`Technical_tester_imports_real_M2LB_discovers_plans_runs_and_reports`, one `[BrowserFact]` opt-in on
`BIRKNEXT_M2LB_MANUAL_ARCHIVE`, `BIRKNEXT_M2LB_COMPONENT_ARCHIVES`, frontend and backend URLs).
Data: the REAL `AIAssisted/testdata/M2LB.zip` + `M2LB.Common.zip`, imported through Project Sources (Prosjektkilder).
Screenshots: `%TEMP%\birknext-shots\tt-a-*.png` (or `BIRKNEXT_PLAYWRIGHT_SHOTS`). Every step asserts that no page error happened so far.

STATUS: DRAFT, updated after the last run (see "Runs").

## Runs

| # | Started | Command | Outcome |
|---|---|---|---|
| 1 | 18:14 | `powershell -NoProfile -File scripts\run-workflow-tests.ps1 -OutDir "$env:TEMP\birknext-wf-A" -Classes TechnicalTestingRealM2lbJourneyTests -M2lbArchive AIAssisted\testdata\M2LB.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip` (publish + run, 42 min) | FAIL in step 1 after 45 s. The runner also runs `RealM2lbManualTestingTests` whenever `-M2lbArchive` is given (7 m 45 s, failed; not owned by this journey). That test had already imported M2LB into the same database, so M2LB.zip was not preselected in the Project Sources dialog ("Velg minst én ZIP-fil", aria-pressed=false). Fix in test: the tester clicks the M2LB chip when it is not preselected. |
| 2 | 18:56 | same with `-NoPublish`, M2LB archive given as env var `BIRKNEXT_M2LB_MANUAL_ARCHIVE` instead of `-M2lbArchive` (only this class runs, fresh DB) | Step 1 PASS (queue `M2LB.zip=Imported \| M2LB.Common.zip=Imported`, current application M2LB). FAIL in step 2: Teknisk testoversikt shows "Velg modulen du tester" with a `Modul` picker and no next action until a module is chosen (multi-module project). App behaviour is right; test expectation was wrong. Fix in test: choose SkoleService + specification on the overview first. |
| 3 | 19:11 | same as run 2 | (pending) |
