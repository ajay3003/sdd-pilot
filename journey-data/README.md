# Journey data

Data that the Playwright journey tests build and import: **one subfolder per journey**, each with the script that builds its files and the
files it builds. The scripts are committed; the files they build are not when they contain real project source (`/journey-data/**/*.zip` is
git-ignored, because they are cut from the real `M2LB.zip`, which the repository deliberately does not commit: `AIAssisted/testdata/*` is
ignored too). Small, synthetic, hand-written files that the journeys only read stay in `AIAssisted/testdata/journeys/`.

**Never a project source.** This folder holds the marker file `.birknext-ignore`: Prosjektkilder (Importer fra prosjektmappen) leaves a folder
with that marker, and everything under it, out of its «Forslag» and never opens a file there — even when the project's folder is the repository
or one of its parents. Put the marker in any other folder with test-only ZIPs. (2026-12-13: the story-status ZIPs used to be written to
`AIAssisted/testdata/story-status/`, inside the folder Prosjektkilder searches, and showed up as «M2LB-storystatus-v1.zip» next to M2LB.zip.)

**Building.** `scripts\run-workflow-tests.ps1 -M2lbArchive <path>\M2LB.zip …` runs every `journey-data/<journey>/build-*.ps1` with
`-Source <that M2LB.zip>` before the tests when the journey's ZIPs are missing or older than `M2LB.zip`, so a fresh checkout just works. To
build by hand, run the script (`-Source` defaults to `AIAssisted\testdata\M2LB.zip`, the output goes next to the script).

## story-status/

Used by `StoryStatusRealM2lbTests` (Testoversikt «Brukerhistorier» after a new import, on both boards). The test finds the ZIPs next to
`-M2lbArchive` or in `journey-data/story-status/` of the repository (`BIRKNEXT_REPOSITORY_ROOT`, or found by walking up from the test's folder),
and fails naming the build script when either is missing.

| File | What it is | How it was made |
|------|------------|-----------------|
| `build-storystatus-zips.ps1` (committed) | Rerunnable PowerShell script that builds both ZIPs from `AIAssisted/testdata/M2LB.zip` (`-Source`, `-OutDir` to override; the output defaults to this folder). | Written by hand. Each file keeps its line endings; the output files are replaced on every run. |
| `M2LB-storystatus-v1.zip` (built, git-ignored, ~110 KB) | A small cut of M2LB.zip with the same root layout and application identity (imported as `M2LB.zip`, no root .sln): the root README/CLAUDE/.gitignore/.order/nuget.config, `Frontend/specs/002-child-search-profile`, `008-school-child-reports-page` and `009-school-overview-page`, `Proxy/specs/001-proxy-initial-setup` and the source `Proxy/src/M2LB.Proxy.Api`. The stories keep their real, mixed task status. | `build-storystatus-zips.ps1` |
| `M2LB-storystatus-v2.zip` (built, git-ignored, ~110 KB) | The next version of the same cut: in 009 every open task tagged `[US1]` or `[US4]` is ticked (US1 and US4 become «US-oppgaver fullført») and a new «User Story 6 - Print the overview» with one scenario and one open task is added; in Proxy 001 the open `[US1]` task T012 and the Phase 2 task it depends on (T006) are ticked (US1 becomes «US-oppgaver fullført», not «venter på avhengighet») and a new «User Story 4 - Operator reloads the routes» is added. | `build-storystatus-zips.ps1` |

Run: `scripts\run-workflow-tests.ps1 -M2lbArchive AIAssisted\testdata\M2LB.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip -Classes StoryStatusRealM2lbTests`
(the runner builds the ZIPs first when they are missing or out of date).

## infrastructure-workspace/

Used by `InfrastructureWorkspaceWorkflowTests` (Source Analysis › Infrastructure: «Per environment» with QA first, the comparison with a
stand-in QA Target Environment, «Use as QA URL…» asking first, and «Production is not shown.»). Unlike story-status, nothing here comes
from a real project: the files are **hand-written and synthetic** («shop», `example.test` hosts, documentation IP ranges 203.0.113.0/24 and
198.51.100.0/24, a fake secret value), so they are committed. The test zips them itself, in memory, at test time; nothing is written to
`AIAssisted/testdata`.

| File | What it is | How it was made |
|------|------------|-----------------|
| `terraform/infra/*.tf`, `terraform/infra/{qa,tt02,prod}.tfvars` (committed) | One root module whose names follow `var.environment` (`app-shop-${var.environment}`, `shop-${var.environment}.example.test`, `kv-shop-${var.environment}` …), a web app with public access off and two IP restrictions, a Front Door custom domain whose host is computed, a Key Vault secret, a Service Bus namespace with a role assignment, a shared Log Analytics workspace, an ambiguous `stshopnonprod` storage account (hidden: it may belong to production) and `terraform.workspace == "tt02"`. | Written by hand. |
| `terraform/infra/prod/edge.tf` (committed) | A layer only production uses (its Key Vault `kv-shop-edge`): hidden. | Written by hand. |
| `build-infrastructure-zip.ps1` (committed) | Builds `Terraform-shop-synthetic.zip` from `terraform/` for trying it by hand in Prosjektkilder (`-OutDir` to override; accepts and ignores `-Source`, which the runner passes to every builder). | Written by hand. |
| `Terraform-shop-synthetic.zip` (built, git-ignored) | The same files as one ZIP. | `build-infrastructure-zip.ps1` |

Run: `scripts\run-workflow-tests.ps1 -Classes InfrastructureWorkspaceWorkflowTests` (no M2LB archive needed).

## infrastructure-review/

Used by `InfrastructureReviewWorkflowTests` (Verktøy › Infrastructure Review). Hand-written and synthetic like infrastructure-workspace, whose
Terraform it reuses: `terraform/infra/review.tf` adds an API app (HTTPS only, TLS 1.0, a health probe), Key Vault access and a sensitive
variable; its `qa.tfvars`/`tt02.tfvars` replace the workspace's (different `sku`, a synthetic plain secret in QA). The test zips it in memory
with a small synthetic shop; nothing is written to `AIAssisted/testdata`. See `infrastructure-review/README.md`.

Run: `scripts\run-workflow-tests.ps1 -Classes InfrastructureReviewWorkflowTests` (no M2LB archive needed).

## dependency-review-gaps/

Used by `DependencyReviewGapsWorkflowTests` (Dependency Review › Build & supply chain) and `DependencyReviewGapsTests` (BirkNext.Api.Tests).
No built files: `DependencyReviewGapsSource.cs` is linked into both test projects and builds a **synthetic** multi-module source as a ZIP in
memory at test time (nothing from M2LB.zip, nothing written to disk). See `dependency-review-gaps/README.md`.

Run: `scripts\run-workflow-tests.ps1 -Classes DependencyReviewGapsWorkflowTests` (no M2LB archive needed).

## pipeline-test-runs/

README only: the journey's synthetic Aspire module is built in memory at test time by `PipelineTestRunsArchive` (Playwright Fixtures), never
written to disk. See `pipeline-test-runs/README.md`.

## resilience-overview/

Used by `ResilienceOverviewWorkflowTests` (Verktøy › Resilience: the table per service with QA values first, the paths with their worst-case
wait or «can't compute», the findings, the Gateway layer from Gateway Review (the Proxy's two routes, so whole paths are computed), Messaging read from Messaging Review (no messaging here), and production never shown). Like infrastructure-workspace, nothing
here comes from a real project: the files are **hand-written and synthetic** («shop», `example.test` hosts), so they are committed. The test
zips them itself, in memory, at test time; nothing is written to `AIAssisted/testdata`.

| File | What it is | How it was made |
|------|------------|-----------------|
| `source/OrderService/…` (committed) | Calls PaymentService through a typed client with a custom pipeline (`AddResilienceHandler`: retry with exponential backoff, then a per-try timeout) whose values come from a `ResilienceOptions` class bound to `appsettings.json` / `appsettings.QA.json` (`appsettings.Production.json` must stay hidden), and sends POST; calls StockService with no resilience at all. A test project (`tests/`) registers a client that must never be read. | Written by hand. |
| `source/PaymentService/…`, `source/StockService/…` (committed) | Both call BankService: PaymentService with the standard handler (retries and per-try timeout set, the rest defaults) and an `HttpClient.Timeout` shorter than its retries; StockService with Polly v7 (`WaitAndRetryAsync` 2^n, `TimeoutAsync(3)`). | Written by hand. |
| `source/BankService/…`, `source/Proxy/…` (committed) | The end of every path, and a YARP gateway (`appsettings.json`: route orders with a 30 s Timeout and a 20 s ActivityTimeout, route stock with neither) that reaches Resilience through Gateway Review. | Written by hand. |
| `build-resilience-zip.ps1` (committed) | Builds `Shop-resilience-synthetic.zip` from `source/` for trying it by hand (`-OutDir` to override; accepts and ignores `-Source`). | Written by hand. |
| `Shop-resilience-synthetic.zip` (built, git-ignored) | The same files as one ZIP. | `build-resilience-zip.ps1` |

Run: `scripts\run-workflow-tests.ps1 -Classes ResilienceOverviewWorkflowTests` (no M2LB archive needed).

## messaging-review/

Used by `MessagingReviewWorkflowTests` (Verktøy › Messaging Review: handlers with file:line, findings, the Terraform match without
production, the stand-in checks, «Record in testplans» on the seeded «Meldinger røyktest», no horizontal scroll at 1440 and 390 px).
Like infrastructure-workspace, nothing here comes from a real project: the files are **hand-written and synthetic** («Shop», an order and a
billing service), so they are committed. The test zips them itself, in memory, under a project-named root folder and imports the ZIP as a
new project; nothing is written to `AIAssisted/testdata`. No message is sent anywhere: the checks run on BirkNext's stand-in.

| File | What it is | How it was made |
|------|------------|-----------------|
| `source/OrderService/**`, `source/BillingService/**` (committed) | Two services using Wolverine over Azure Service Bus: a fluent service policy (`RetryWithCooldown(100ms, 1s).Then.MoveToErrorQueue()`), retry attributes, a handler's own `Configure(HandlerChain)`, a queue name from `appsettings.json`, a computed queue name, `AutoApplyTransactions` with a SQL Server message store (an outbox), a controller that saves and sends without an outbox, `DisableDeadLetterQueueing()` and `[RequeueOn]` without a limit. | Written by hand. |
| `source/infra/*.tf`, `source/infra/{qa,tt02,prod}.tfvars` (committed) | The Service Bus in Terraform: the topic, subscription and queues the code uses (except `shipping-orders`), and `legacy-export`, which no code uses. | Written by hand. |
| `source/infra/prod/reconcile.tf` (committed) | A production-only queue: hidden, counted as «1 resource hidden because it may belong to production». | Written by hand. |
| `build-messaging-zip.ps1` (committed) | Builds `Messaging-shop-synthetic.zip` from `source/` (root folder `Shop/`; `-OutDir` to override; accepts and ignores `-Source`). | Written by hand. |
| `Messaging-shop-synthetic.zip` (built, git-ignored) | The same files as one ZIP. | `build-messaging-zip.ps1` |

Run: `scripts\run-workflow-tests.ps1 -Classes MessagingReviewWorkflowTests` (no M2LB archive needed).

## gateway-review/

Used by `GatewayReviewWorkflowTests`. Synthetic (a small shop with a YARP proxy, written by hand; no M2LB source): see
[gateway-review/README.md](gateway-review/README.md). The test builds its files in memory; `build-gateway-zip.ps1` writes the same project as
`Shop-gateway.zip` (git-ignored) for a manual run.
