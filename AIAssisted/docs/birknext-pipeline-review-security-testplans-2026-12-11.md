# Pipeline Review: security checks, Testplans view, seeded plan, Verktøy (2026-12-11)

Requests:
- «Pipeline security checks: … Maybe we can have similar functionality as we did in AQR and PTR in Pipeline review .. new tab etc.. create seeded testplan like iteration14... all....»
- «And this should be moved to verktøy + userguide»
- «Journey tests for PTR and pipeline review are also important»
- «Also ui tests - with screenshots»

This builds the five items queued in §6 of `birknext-ptr-real-calls-reuse-delivery-2026-12-10.md`.

## 1. What was built

| Area | What |
|---|---|
| Rules (backend) | `PipelineSecurityRules` adds six checks over the expanded pipelines (local templates included): **No placeholder scans**, **Code scan (SAST/MSDO) runs**, **Every delivery pipeline scans**, **Image scan before push** (same job, lower order; a scan after the push fails), **Image scan blocks (QA/prod)** (continueOnError / `enforce`-like template parameter; report-only allowed in dev/test/sandbox), **Nightly rescan of deployed images** (scheduled image scans per deployed environment; prod Not required while nothing deploys there). |
| Analyzer | Template parameters of the narrow form `${{ eq/ne(parameters.x, 'literal') }}` are kept and evaluated per pipeline (M2LB's `enforce: ${{ eq(parameters.environment, 'qa') }}`). `EffectivePipeline.Expansions` records every template expansion and its parameters. **Snapshots analyzed before this change need re-analysis to get the per-environment `enforce`.** |
| Shared rule | `PipelineReviewCaseChecks` (shared/PipelineSecurityChecks.cs) parses the case field «Sjekk i Pipeline Review» (`tech.pipeline-review-checks`, English labels plus Norwegian aliases) and judges a case: Passed / Failed / Partly checked / Not checked. `ReviewCaseVerdict` and `ReviewCaseWrite` are in ToolTestPlans.cs and shared with API review. |
| Common write-back | `RecordReviewVerdictsAsync` records Bestått/Feilet by the tool on active plans, current round, once per marker. Run API Quality Review now uses it too (refactored, same behaviour). Pipeline Review records with the marker `pipeline-review-snapshot:{id}:r{rules}`, so each snapshot is recorded once. |
| API | `GET api/pipeline-review/testplans`, `POST api/pipeline-review/testplans/record`. |
| Pipeline Review page | **Review \| Testplans** page views, as in AQR and PTR. A new **Security** tab (also `?view=security`) lists each check with its per-pipeline lines and their file:line (passing lines hidden until asked). **Testplans** (`?view=testplans`) lists cases naming checks, with «now» against the snapshot, the recorded result, search, filters, pagination and **Record in testplans**. Archived plans are disabled with the standard tip; deleted plans are not listed. |
| Testplaner | Badge «Sjekkes av Pipeline Review» (`TestPlanSummary.PipelineReviewChecked`). |
| Seeded plan | `m2lb-pipeline-sikkerhetsskanning` (Technical, editable, the six M2LB service folders as markers): 11 SEC cases in 4 groups. SEC-01, SEC-11, SEC-06/07 and SEC-08 are checked by Pipeline Review. The negative test, run logs, frontend scan and the prod decision stay manual. |
| Menu | Pipeline Review moved from Source & Architecture to **Verktøy** (main menu) and to the Technical Testing sidebar's Verktøy group. Documentation catalog section = Verktøy. Feature Visibility follows the catalog. |
| User guide | Pipeline Review: location, `#pipeline-review-security` (the six checks, «configured is not ran»), `#pipeline-review-testplans` (record rules, archived), the seeded plan. Search keywords added. |

## 2. Result on the real M2LB source (testdata/M2LB.zip, regression test)

| Check | Result |
|---|---|
| No placeholder scans | **Fails**: 26 pipelines use `security-devops-scan.yml`, which runs no scanner |
| Code scan (SAST/MSDO) runs | **Fails**: 26 of 26 delivery pipelines (only a placeholder) |
| Every delivery pipeline scans | Configured (the frontend runs «Check for vulnerable packages») |
| Image scan before push | Configured (24 pipelines) |
| Image scan blocks (QA/prod) | Configured: blocks in QA; report-only in dev (allowed) |
| Nightly rescan | Configured for dev and qa (`30 3 * * *`); prod Not required |

This matches the story's own verdict: Trivy is implemented, and MSDO and the frontend SAST are a disabled placeholder.

## 3. Verification

- PerformanceTestplansWorkflowTests: **passed** (18 s; screenshots ptr-*.png).
- PipelineReviewSecurityWorkflowTests: failed on the first rerun, because the seeded plan's markers (.pipeline/Frontend/PersonService) never matched: seeding reads project and spec-document folders only. Fixed: the seed now uses the six M2LB service folders like the other M2LB seeds, and the journey archive has them. Not rerun yet.
- CoreTesterJourney: 2/2 passed.

## Follow-up 2026-12-11: Utdanning API (`GET /api/skole/v1/utdanning/code-lists`)

- **API credential per API area** in Target Environments → Authentication → API credentials (OAuth2 client credentials or API key, encrypted, never seeded). A call uses the credential for its longest matching area, then the environment's own, then the unattended/attended sign-in. Plain-language tooltips explain how it differs from the other sign-ins.
- **«Pålogging for kallet»** case field: «Egen» = always the tester's own sign-in, never an API credential.
- Seeded Skolenærvær plan: **SN-API-09** rewritten (app role Utdanning.Write, expects 200 and the four code lists); new **SN-API-11** (same call with «Egen», expects 403).
- Guide: «API credentials» section (#api-credentials) and «Whose sign-in a case uses» in AQR.

- Backend: `PipelineSecurityRulesTests` (7, including the M2LB regression test), Pipeline Review, analyzer, API review, seeded plans and ToolTestPlans. The seeded-plan pins now include the new plan.
- Web: the full suite passed (11,104 passed, 2 skipped). New: `PipelineReviewTestplansPanelTests` (4). Updated pins: nav sections, feature taxonomy, TT workspace, Pipeline Review tabs, workflow lanes («Verktøy» lane for PTR and Pipeline Review).

## 4. Gaps and limitations

- «Configured» is configuration only. That Trivy really stops a vulnerable image needs the negative test (SEC-03) and run logs (SEC-04/05). These stay manual by design.
- Template expressions other than `eq/ne(parameters.x, 'literal')` are still not evaluated. A blocking switch set that way shows «Not known whether it blocks».
- The environment of a nightly rescan comes from the template's `environment` parameter, or else from the job name.
- Old snapshots: re-analyze in Source Analysis to get the per-environment `enforce`.
- A source-only project no longer lists Pipeline Review among the Source path links. Pipeline Review is now a tool (Verktøy); the reviews list still shows it, in the Verktøy lane.

## Follow-up 2026-12-11: API areas (all areas, sign-in kind, not supported)

- Target Environments → Authentication → API credentials now lists **API areas**: each area's sign-in (Your sign-in / Client credentials / API key / No sign-in), app role and state (Uses your sign-in, Ready, Needs an API credential, Not supported). Never a secret.
- Seeded per environment from `ApiAreas/m2lb-api-areas.json` (read from M2LB's proxy routes, access rules and Terraform app roles) when M2LB is imported; seed set «API areas (M2LB)» with Restore missing / Reset to default.
- Runs: a case in an unsupported area stops with «Not supported: … » and the reason; a case in an app-only area without a credential stops with what to add (unless «Pålogging for kallet» = Egen).
- «Add credential» on an area prefills area, kind and Bufdir's token endpoint; a «<…>» scope is a placeholder, never a value.
- Tests: ApiAreaStoreTests (5), direct-run not-supported/needs-credential test, panel test; focused backend 209 passed, full web suite passed apart from two timing tests that passed on rerun.
