# pipeline-test-runs

Used by `PipelineReviewSecurityWorkflowTests.Tests_tab_shows_which_tests_each_pipeline_runs_what_is_built_but_not_run_the_opt_in_and_result_publishing`
(Pipeline Review → Tests → «Which tests each pipeline runs»).

**Nothing is stored here but this README.** The journey's ZIP is fully synthetic and small, so it is built in memory at test time by its
builder, `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Fixtures/PipelineTestRunsArchive.cs`, and uploaded straight to Import. It is
never written to disk, never cut from `M2LB.zip`, and this folder has no `build-*.ps1`, so `scripts\run-workflow-tests.ps1` has nothing to
build for it.

| Path in the ZIP | What it is |
|-----------------|------------|
| `Aspire/global.json` | `"test": { "runner": "Microsoft.Testing.Platform" }` — `--report-trx` needs the TRX extension in every test project it runs. |
| `Aspire/Aspire.slnx` | The AppHost, `Aspire.Tests` and `Aspire.E2ETests`. |
| `Aspire/Aspire.Tests/` | Test project with `Microsoft.Testing.Extensions.TrxReport`. |
| `Aspire/Aspire.E2ETests/` | Test project **without** the TRX extension; `ChainTests.cs` skips unless `M2LB_RUN_E2E=1` (the opt-in). |
| `Aspire/.pipeline/aspire-validation.yml` | The fixed form: builds the solution, `dotnet test --project Aspire.Tests/… --report-trx`, `PublishTestResults@2`. Expected: Runs Aspire.Tests; Aspire.E2ETests built but not run; opt-in shown; results published. |
| `Aspire/.pipeline/aspire-nightly.yml` | The old form: `dotnet test --report-trx` with no target in the module folder (the whole solution) and no publish step. Expected: «Likely failure (exit code 5)» and «Test results are not published». |

Run: `scripts\run-workflow-tests.ps1 -Classes PipelineReviewSecurityWorkflowTests` (no `-M2lbArchive` needed for this journey).
