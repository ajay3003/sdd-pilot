# B — Seeded testplans run in each tool, results recorded back, reports (real M2LB)

2026-12-11. Journey class `SeededTestplansInToolsRealM2lbTests`
(`AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/SeededTestplansInToolsRealM2lbTests.cs`), one `[BrowserFact]`
on the REAL M2LB data (`BIRKNEXT_M2LB_MANUAL_ARCHIVE`, `BIRKNEXT_M2LB_COMPONENT_ARCHIVES`).

How it works: one import (M2LB + M2LB.Common from a local folder through Project Sources), then one step per tool. Every step is asserted. A
failing step is collected with its screenshot, so a single run reports on every tool; the test fails at the end if any step failed or if
there was a page error. The step log is written to `%TEMP%\birknext-shots\b-seeded-tools-steps.json` and the screenshots to `%TEMP%\birknext-shots\b-*.png`.
The Target Environment is a QA stand-in with no sign-in (`https://m2lbqa.example.invalid/`), so no real system is reached, nothing is signed in and conditional access is not bypassed.

## Runs

| Run | Command | Duration | Outcome |
|---|---|---|---|
| 1 | `powershell -NoProfile -File scripts\run-workflow-tests.ps1 -OutDir "$env:TEMP\birknext-wf-B" -Classes SeededTestplansInToolsRealM2lbTests -M2lbArchive AIAssisted\testdata\M2LB.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip` (with publish) | publish+build ~35 min (machine shared with other agents); test 58 s | FAIL. M2LB.zip chip not preselected, because the runner always runs `real-m2lb` (RealM2lbManualTestingTests) first in the same database, so M2LB is already imported. **Test fix:** the test chooses the chip when it is not pressed. |
| 2 | same + `-NoPublish` | test 6 min 48 s | FAIL. 3 of 13 steps failed (details below); trx `%TEMP%\birknext-wf-B\results\SeededTestplansInToolsRealM2lbTests.trx` |
| 3 | same + `-NoPublish` | 30 s | FAIL. Environment: `GotoAsync /project-import` timed out after 30 s (1.9 GB free memory). **Test fix:** 120 s timeout for that navigation. |
| 4 | same + `-NoPublish` | test ~2 min | FAIL at step 2. The new workspace switch (Technical Testing) opens `/technical-testing`, not Testplaner, so no `mt-plan` was found and the remaining steps did not run. Step 1 PASS (M2LB AlreadyImported, M2LB.Common Imported, 0.7 min). **Test fix (NOT yet run, deadline):** go back to `/technical-testing/plans` after the switch. |

Note: with `-M2lbArchive` the runner always runs RealM2lbManualTestingTests first (journey A's class). It failed in every run at
`RealM2lbManualTestingTests.cs:61` ("\d+ specifications in \d+ modules and none is chosen yet" not found). That class belongs to journey A and is not changed here.

## Steps (run 2: all steps executed)

| # | Step / URL | Asserted | Observed | Screenshot | Result |
|---|---|---|---|---|---|
| 1 | Import, `/project-import` | every queue item is Imported or AlreadyImported; the current application is M2LB | `M2LB.zip=AlreadyImported \| M2LB.Common.zip=Imported` (1.3 min) | b-1-import.png | PASS |
| 2 | Technical Testing → Testplaner, `/technical-testing/plans` (all pages via «Vis flere») | at least one seeded/protected plan; the pipeline plan has «Sjekkes av Pipeline Review»; the M2LB.Common Renovate plan links to Dependency Review | 14 plans, see table below | b-2-technical-testing-testplaner-seeded-plans-and-tool-badges.png | PASS |
| 3a | Pipeline Review: `/pipeline-review?view=security`, then `?view=testplans`, «Record in testplans» | Security loads; the plan is listed with its cases; «Record in testplans» shows a notice; the plan's execution has latest results by «Pipeline Review» | Security: pipe-placeholder-scans=Fail, pipe-code-scan=Fail, pipe-every-pipeline-scans=Pass, pipe-image-scan-before-push=Pass, pipe-image-scan-blocks=Pass, pipe-nightly-rescan=Pass. Before: SEC-01/SEC-11/SEC-08 now=passed, SEC-06/SEC-07 now=failed, all recorded=none. Notice «Recorded 5 results: 3 passed, 2 failed.» After: recorded = passed/passed/failed/failed/passed. Execution by Pipeline Review: 3 Passed, 2 Failed | b-3a-pipeline-security.png, b-3a-pipeline-testplans-before.png, b-3a-pipeline-review-record-m2lb-sikkerhetsskanning-i-pipelines-msdo-trivy-nattlig-rescan.png | PASS |
| 3b-1 | Dependency Review via the plan's «Kjør i Dependency Review», `/dependency-review?section=automation&plan=m2lb-renovate-skolenaervaer` | opens ?section=automation; after the review, Automation lists the answered REN cases and the not-answered ones | First visit: «Review» clicked, Automation shown. 7 answered from the files (REN-01 «At any time — no schedule is set…», REN-06, REN-02, R52-01, R52-05 «Merged automatically for 17 of 19 checked packages», R52-03, R52-07 «6 packages are ignored…»), 11 not answered by the files. 0 results on the plan: Dependency Review shows evidence and writes no result (by design) | b-3b-dependency-review-automation-m2lb-renovate-regler-for-skolen-rv-r-modulene.png | PASS |
| 3b-2 | Dependency Review, `/dependency-review?section=automation&plan=m2lb-common-renovate` | same | **The page opened on Summary, not Automation**: the stored M2LB review was shown at once and the `?section=automation` link was ignored. The M2LB.Common component is under «Can be added», not in the review. `rc-case` was not visible within 60 s | b-3b-dependency-review-automation-m2lb-common-renovate-og-automatisk-versjons-kning.png | FAIL (open defect DR-1, below) |
| 3c-1 | AQR Automated testplans via «Kjør automatisk i API Quality Review», `/api-quality-review?view=testplaner&plan=m2lb-us52881-kodemappinger&autorun=1` | the plan is selected; the automatic run says what it did or why it waits; every case whose «Runs as» is not ready has Run disabled with a reason | autorun line «Automatic run:» shown; 13 cases, none marks «Runs as» not ready (no `data-ready=false`), so none is held; each Run is enabled with the tip «Send the case's request to the Target Environment and check the answer»; no result by API Quality Review on the plan | b-3c-aqr-automated-testplan-us-52881-kodemappinger-via-api-quality-review.png | PASS |
| 3c-2 | same for `plan=m2lb-us51990-skoletjeneste` | same | autorun «Automatic run:»; 4 cases, none held, Run enabled; no result recorded | b-3c-aqr-automated-testplan-us-51990-skoletjeneste-via-api-quality-review.png | PASS |
| 3d | AQR «Testplans checked by API review», `/api-quality-review?view=api-review` | every plan with «Sjekkes av API review» is listed with its cases; recorded state shown | M2LB – Sikkerhetstest: 1 case [Sign-in required] = none. Kode 6/7 – API-kall ende til ende: 1 case (K67-API-11) [Sign-in required] = none. US 52854 – GraphQL-eksponering utenfor Local: 4 cases [Nitro], [Introspection policy], [Schema download], [all three] = none. Run line: «No review run is stored for this environment yet…». A real review run needs a QA sign-in, so it was not run: these cases stay not run, with that reason | b-3d-aqr-testplans-checked-by-api-review.png | PASS |
| 3e | IQR → Skolenærvær, `/integration-quality-review?view=skolenaervaer`: «Kjør alle tester», then «Registrer i testplaner» | dry run stored; record writes results by «Integration Quality Review» on «Skolenærvær – API-kall ende til ende», or is disabled with its reason | Dry run «0 av 5 scenarioer er klare – 5 mangler noe» (all missing input: Dato fra, Child identity, Instance owner party id, Expected outcome). «Registrer i testplaner» was enabled and clicked, but **no result by Integration Quality Review** appeared on the plan. Run 2's wait was wrong: it matched the dry-run message, not the record outcome, so it could have read the plan too early | b-3e-iqr-skolenaervaer-dry-run-and-record.png | FAIL (test fix: wait for `snt-record-notice` or the «Allerede registrert» tip, and log the notice. Not yet verified) |
| 3f | Performance Test Review → Automated testplans, `/performance-test-review?view=testplans` | loads; lists plans or says none | 1 plan «M2LB – Ytelsestest»: 4 performance cases of 16, 0 passed, 0 failed; each case recorded=none; no Run button per case (k6 against a target is not started here) | b-3f-performance-test-review-automated-testplans.png | PASS |
| 3g | Frontend Quality Review → Automated testplans, `/frontend-quality-review?view=testplans` | loads; with no run, recording is not possible | 1 plan «M2LB – Universell utforming (WCAG 2.1 AA)»: 2 frontend cases of 10; «No review has run for this Target Environment yet…»; no «Record in testplans» button shown (no run) | b-3g-frontend-quality-review-automated-testplans.png | PASS |
| 4 | Testrapport, `/technical-testing/plan-execution?plan=<pipeline plan>&view=rapport` (and Testgjennomføring without `view`) | the report body names «Pipeline Review» | «Resultater 27 % bestått · Bestått 3 · Feilet 2 · Blokkert 0 · Ikke kjørt 6 … Testere: Pipeline Review · Miljø: Pipeline source (M2LB.zip) · Kjørt 5 av 11 testtilfeller · 1. Trivy før push og blokkering i QA 2/5 …» | b-4-execution-pipeline-review.png, b-4-testrapport-pipeline-review-m2lb-sikkerhetsskanning-i-pipelines-msdo-trivy-nattlig-rescan.png | PASS |
| 4b | Test Execution & Evidence, `/execution-results` | loads; the Skolenærvær dry run is listed (user guide: «Dry runs are also in Execution Results») | the page showed «Denne siden er ikke en del av arbeidsområdet du har valgt (Manual Testing) … Bytt til alle moduler», with no list | b-4b-execution-results.png | FAIL (test fix: the journey now switches to the Technical Testing workspace after the import and presses «Bytt til alle moduler» here. Not yet verified) |
| 5 | Page errors | no uncaught page error | none | — | PASS |

### Testplaner after the import (step 2)

| Plan | Seeded / protected | Tool badges | Tool link |
|---|---|---|---|
| M2LB – Ytelsestest | protected | — | — (its 4 performance cases show in PTR → Automated testplans) |
| US 52881 – kodemappinger via API Quality Review | seeded | Automatisert · API Quality Review | Kjør automatisk i API Quality Review |
| US 51990 – Skoletjeneste via API Quality Review | seeded | Automatisert · API Quality Review | Kjør automatisk i API Quality Review |
| M2LB – Universell utforming (WCAG 2.1 AA) | protected | — | — (2 frontend cases show in FQR → Automated testplans) |
| Skolenærvær – API-kall ende til ende | seeded | Sjekkes av Integration review | — |
| M2LB – Sikkerhetstest | protected | Sjekkes av API review | — |
| M2LB – Renovate-regler for skolenærvær-modulene | seeded | Automatisert · Dependency Review | Kjør i Dependency Review |
| M2LB – Sikkerhetsskanning i pipelines (MSDO, Trivy, nattlig rescan) | seeded | Sjekkes av Pipeline Review | — |
| M2LB – Personverntest | protected | — | — |
| Kode 6/7 – API-kall ende til ende | seeded | Sjekkes av API review | — (no «Kjør automatisk» link: not tagged Automatisert) |
| M2LB – Iterasjon 14 | seeded | — | — |
| US 52854 – GraphQL-eksponering utenfor Local | seeded | Sjekkes av API review | — |
| M2LB.Common – Renovate og automatisk versjonsøkning | seeded | Automatisert · Dependency Review | Kjør i Dependency Review |
| M2LB – Admin – Teknisk funksjons- og tilgangstest | protected | — | — |

## Findings

- **DR-1 (open defect, not fixed):** `/dependency-review?section=automation&plan=…` opens on **Summary**, not Automation, when a stored review of
  the project's snapshot already exists (the second Renovate plan, after the first plan's review was stored). `DependencyReview.razor`
  `OnInitializedAsync` reads `?section=` into `_linkedSection`, and `Show()` (around line 2330) uses it once. Yet the page showed Summary. The
  cause is not confirmed, so the product was not changed. In addition, the M2LB.Common plan's cases are answered from the M2LB.Common source, which is
  only under «Can be added» in the M2LB review. The test now records where the page landed and clicks Automation to collect the
  evidence. The step still fails on the landing assertion.
- **AQR, nothing held:** on the real M2LB plans US 52881 / US 51990 no case says it needs a sign-in («Runs as» is not shown), so nothing is
  held. Each case's Run is enabled and the autorun sends to the stand-in host, which does not resolve. No result was recorded by API Quality Review. The
  sign-in cases are in «Testplans checked by API review» (M2LB – Sikkerhetstest, Kode 6/7 K67-API-11: «Sign-in required», not run).
- **IQR record (step 3e):** not verified after the test fix (run 4 stopped at step 2). If it still records nothing, the cases of «Skolenærvær – API-kall ende til ende» do not name the dry run
  in «Sjekk i Integration review», or the record of a dry run with 0 of 5 ready writes nothing.
- No page errors in any run.

## Final state

The latest complete run is run 2: 10 of 13 steps PASS, 3 FAIL (3b-2 DR-1 product defect, 3e IQR record, 4b Execution Results workspace), trx outcome **Failed**.
The test fixes made after run 2 (Technical Testing workspace switch plus return to Testplaner, DR landing check that continues to Automation,
the IQR record wait, Execution Results via «Bytt til alle moduler», 120 s timeout for the import page) **have not passed a full run yet**: the deadline
came before a run 5. Next: run the command above with `-NoPublish`. 3b-2 is expected to keep failing until DR-1 is fixed.

## Changed files

- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/SeededTestplansInToolsRealM2lbTests.cs` (new)
- `AIAssisted/docs/testing/technical-testing-journeys/B-seeded-testplans-in-tools.md` (this report)

No product code changed.

## 2026-12-12 — final hardening

**Result: PASSED — 18 of 18 steps** (final round, run 4: fresh database, 3 m 26 s, 0 page errors). Earlier runs this round failed on
test defects (now fixed): the M2LB import was not made current after «AlreadyImported» (and a synthetic import of M2LB's folders, also
application M2LB, was taken for it); step 3c read the automatic-run summary before the run finished and counted results another class had
recorded on the shared plan.

| Step | Asserted | Observed |
|---|---|---|
| 1 Import | M2LB.zip + M2LB.Common.zip through Project Sources; the import named M2LB current | both Imported (0.8 min) |
| 2 Testplaner | seeded/protected badges; «Sjekkes av Pipeline Review»; a Renovate plan runs in Dependency Review | 14 plans with the expected badges and run links |
| 2b US 52881 (DEF-D1) | exactly 13 cases, unique ids and titles, each with steps; plan execution opens | 13 cases, 3 steps each, no empty duplicates |
| 3a Pipeline Review | security checks per pipeline; «Record in testplans» records them | 2 Fail + 4 Pass checks; «Recorded 5 results: 3 passed, 2 failed», shown on the plan |
| 3b Dependency Review (×2) | `?section=automation&plan=…` lands on Automation (DR-1); M2LB.Common's plan answered from M2LB.Common's own files (P9) | landed on «automation»; 4 cases answered from the files each |
| 3c AQR US 52881 / US 51990 | the stand-in host does not resolve: «0 sent — N could not reach the target»; every case recorded as Blocked (not run) by API Quality Review **during this step**; never a pass | 13 and 4 cases unreachable, recorded Blocked |
| 3c-auth AQR | an environment that requires sign-in, no sign-in: every case held with the reason, nothing sent (P3) | «0 sent — 4 cases held, not sent. Held, not sent: …» |
| 3d AQR checked by API review | each plan's cases with their review check and «none» recorded until a review runs | as asserted |
| 3e IQR Skolenærvær | dry run «0 av 5 scenarioer er klare»; nothing recorded from a dry run (P4) | as asserted |
| 3f PTR Automated testplans | performance cases listed with their recorded state | 2 plans, recorded=none |
| 3g FQR Automated testplans | «No review has run for this Target Environment yet» — no result invented | as asserted |
| 4 Testrapport (×3) | Testgjennomføring and Testrapport name the tool; Pipeline: 3 Bestått, 2 Feilet; AQR: blocked, never «kjørt i QA» | as asserted |
| 4b Execution Results | tool results visible in Test Execution & Evidence | as asserted |
| 5 | no page errors | none |

Verification level: UI, Funksjonell, Data (API read-back). Integrasjon only against unresolvable / local stand-ins; Miljø not reached.
Screenshots: `%TEMP%\birknext-shots-rerun3\b-*.png`; steps: `b-seeded-tools-steps.json`.
