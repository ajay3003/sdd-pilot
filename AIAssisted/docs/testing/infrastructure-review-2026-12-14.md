# Infrastructure Review — design (2026-12-14)

Verktøy › **Infrastructure Review** (`/infrastructure-review`): what the Terraform of the imported project declares for QA and TT02, checked
against the Target Environments, before a tester smoke-tests the infrastructure in QA. English page; the seeded testplan and the user guide are
Norwegian. Approved by the user: «yes, make Infrastructure Review in Verktøy».

## Why

Source Analysis › Infrastructure already shows the Terraform inventory (resources, variables, access, per environment). It answers «what is
there?». A tester preparing a QA round needs another answer: «is what Terraform declares for QA what my Target Environment points at, and
what should I smoke-test after a Terraform change?». Infrastructure Review is that answer, with every row backed by file:line, and it feeds the
Story closure check when a story changes infrastructure files.

## Never production

- The server removes production first (`InfrastructureProduction.Hide`, idempotent) and the rules review only QA, Test (TT02 and other `tt##`/
  `at##`/test names) and Development environments (`InfrastructureReviewRules.Reviewed`). Unknown/custom environments (e.g. `sandbox.tfvars`)
  are hidden too; only counts are returned (`ProductionHidden`, `HiddenEnvironments`, `HiddenTargets`).
- `[ProductionNotShown]` filters every read endpoint again.
- The page sends only Target Environments of kind QA, Test or Development (`InfrastructureReviewPresentation.Targets`); Production, RC, Local and
  Custom never leave the browser, and the server applies the same rule (`InfrastructureReviewRules.TargetKind`).
- There is no reveal toggle.

## Where Terraform is read

Only Source Analysis parses Terraform (the guard `InfrastructureConsumerMigrationTests` forbids it elsewhere in BirkNext.Api). Infrastructure
Review reads the stored `InfrastructureEvidence` and `ConfigurationEvidence` of the snapshot. Two facts were missing and were added to the
Source Analysis analyzer, **v6** (`InfrastructureAutomationText.HealthAnalyzerVersion`):

- health probe paths (`site_config.health_check_path`, probe paths) kept as written when they are plain URL paths (area «Health»);
- storage `https_traffic_only_enabled` / `enable_https_traffic_only` as a security setting.

A snapshot from v5 is reviewed, with the health check as a limit «Not read» and the advice to import the ZIP again; older than v5 asks to
analyse again.

## The checks (shared, pure: `shared/InfrastructureReviewRules.cs`)

| Check | Ok | Attention | Limit |
|---|---|---|---|
| Addresses vs Target Environments | Matches (whole host equal) | Differs | Missing (Target Environment has no URL), computed only, not stated |
| Health probes | Declared (and equal to the Target Environment's Health endpoint path) | Declared path differs from the Health endpoint | Not stated; not read (v5) |
| HTTPS, TLS and public access | https_only true; TLS ≥ 1.2 | https_only false; TLS < 1.2 | Not stated (web/function apps; apps/storage/db/cache for TLS). Public access is Info |
| Identity and Key Vault access | App identity; a Key Vault with an access assignment scoped to it | — | No identity; no assignment found |
| Drift between QA and TT02 | Same | Values / resources that differ or exist on one side (the environment's own name is neutralised) | Not comparable; no QA or no TT02 |
| Secrets written as plain values | — | A secret/sensitive connection string in a tfvars or settings file, or a sensitive variable with a literal default: **key name and file:line only** | — |
| Environments on one side only | Both sides | — | Terraform environment without a Target Environment, or the reverse |

**Never greener than the details.** «Not stated in Terraform» is always a limit. A check with one attention row is «Attention»; with a limit and
no attention it is «Limits», never «Stated». The page readiness (shared `ReadinessEngine`) is Not ready without Terraform, Ready with limits for
any attention or limit row, and Ready only when every row is stated.

Address comparison uses the whole host (`InfrastructureReviewRules.Host`), stricter than the first-label comparison Source Analysis uses for its
QA-URL suggestion: «shop-qa.example.test» vs «shop-qa.elsewhere.test» differs.

**Secrets.** Values never exist in the evidence: Configuration classifies tfvars and settings entries and keeps only redacted shapes. The rows
name the key and the file:line. Production files, custom-environment files and production-marked paths are left out.

## The page

Tabs Overview / Environments / Checks / Testplan, BirkNext.Ui kit only (PageTitleRow + ReadinessPill + ReadinessCard, StatusSummary,
CheckList/CheckRow with SourceRef, Details/FactRow, ToggleGroup, EmptyState, Tag). No new kit component was needed: the row's explanation and
what to do go on the CheckRow detail line, the full explanation is the label's tooltip. Setup (readiness, how to read) is above the results.
A link to Source Analysis › Infrastructure is on the Overview and in «How to read this page». Hidden in Feature Visibility: an EmptyState with
«Open Feature Visibility», nothing is read.

**Menu position:** Verktøy, right after Pipeline Review and before Gateway Review (Technical Testing, Developer and Architect groups and
`ToolRoutes`). Reason: infrastructure is the layer the gateway, resilience and messaging run on, and Pipeline Review is what deploys it — the
order follows the delivery: pipeline → infrastructure → gateway → resilience → messaging.

## Seeded testplan «Infrastruktur røyktest i QA»

Seeded by the shared seed rule (`ToolSeededDefinitionsAsync`, key `infrastructure-review-smoke:<application>`) when the snapshot holds
non-production Terraform; add-missing only, editable and deletable (not protected), Technical, manual, environment QA. Cases (read-only checks
a tester does in QA): INFRA-01 QA-adressene svarer, INFRA-02 Helseendepunktene svarer, INFRA-03 HTTPS er påkrevd (P1); INFRA-04 Appene når
hemmelighetene sine, INFRA-05 QA og TT02 er satt opp likt (P2). The description says what is left to the developers and the pipeline:
terraform validate and plan, policy and security scanning (tfsec, Checkov), module tests and the deployment itself.

## Story closure hook

`InfrastructureReviewClosureFacts` (`IClosureInfrastructureFacts`): a story whose changed files include Terraform/Bicep files, files under
`terraform/`, `infra/`, `infrastructure/`, `iac/`, or a file the snapshot's Terraform evidence holds (production files never count) gets
«Run Infrastruktur røyktest i QA in QA» under «Automated tests». Verified only by a passed result recorded in a QA testmiljø after the merge;
Failed when the latest such result failed; otherwise a Limit (no project = «choose a project»). Same shape as the Gateway hook.

## Resilience: ~~skipped~~ done (known gaps, 2026-12-14)

Done: `InfraReviewResult.Resilience` feeds the Resilience overview's fourth layer «Infrastructure» (health probes with path and interval,
platform timeouts from analyzer v7); see resilience-overview-2026-12-14.md. The original reasoning:

`IResilienceFactSource` has the layers Gateway, Http and Messaging and the aspects timeouts, retries, backoff, circuit breaker, hedging and
fallback. Terraform declares none of those (App Service has no request timeout or retry setting in Terraform), and a health probe has no
Resilience aspect; adding it would need a fourth layer and change the Resilience overview's model. So Infrastructure Review offers nothing to
Resilience for now. Follow-up if wanted: an «Infrastructure» layer with health probes as a «Health» aspect.

## Tests

- `InfrastructureReviewRulesTests` (synthetic Terraform through `SourceEvidenceFixtures.Analyze`): every check, the secret value never in the
  JSON, production never in the JSON, an unknown environment hidden, production targets never compared, whole-host comparison, v5/v4
  snapshots, the story impact, TLS spellings.
- `SourceDrivenPlanningTests.InfrastructureReview`: seeded once, five cases, editable; not seeded without Terraform or with production only.
- `StoryClosureInfrastructureFactsTests`: Limit, Verified after merge in QA, Failed, before merge / other environment does not count,
  production files never trigger, the rules include the row.
- bUnit `InfrastructureReviewPageTests`; guards FeatureVisibilityInventory, NavMenuLayout, PageLayoutOrder, UserGuidePage, UiTemplateSourceScan,
  InfrastructureConsumerMigration.
- Playwright `InfrastructureReviewWorkflowTests` (journey-data/infrastructure-review, synthetic, never QA).
