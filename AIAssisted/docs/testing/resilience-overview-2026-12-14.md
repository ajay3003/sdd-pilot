# Resilience overview (2026-12-14)

Verktøy › **Resilience** (`/resilience-review`) answers «what happens when service X is slow or down?» per service. It joins three layers:
HTTP between services (read from the source here), the gateway (Gateway Review) and messaging (Messaging Review). BirkNext never calls a
service from this page.

## Where it lives and why

It is a Verktøy page next to Pipeline Review and Gateway Review, not a Source Analysis tab. It is a cross-layer analysis with readiness,
findings and links to the other reviews, like the other tools. Source Analysis › Architecture stays a snapshot explorer. The page is
switched by **System Settings › Feature Visibility › Resilience** (key `ResilienceReview`, on by default). The switch hides the sidebar row
(Verktøy, plus the Developer and Architect workspace groups). A deep link to a hidden page shows only «Resilience is turned off», with a link
to Feature Visibility.

## Contract and adapters (`AIAssisted/shared/ResilienceContracts.cs`)

| Name | What it is |
|------|------------|
| `ResilienceLayer` | Gateway, Http, Messaging, Infrastructure (known gaps 2026-12-14). |
| `ResilienceFact` | One caller → dependency in one environment: timeouts (per try, total, HttpClient.Timeout), retries + backoff, circuit breaker, hedging, fallback / dead-letter, gaps (values BirkNext can't see, with the reason), methods, Idempotency-Key, notes, evidence (file:line). |
| `ResilienceFactSet` | One layer's facts for a snapshot, with the state (Reviewed, NothingFound, NotAnalysed, NotAvailable), a note and the review page link. |
| `IResilienceFactSource` | The adapter each layer comes through: `ResilienceFactSet Read(IqrSourceSnapshot?)`. |
| `HttpResilienceFactSource` | Reads `IqrSourceSnapshot.HttpResilienceEvidence`, which `HttpResilienceSourceAnalyzer` stores during the Source Analysis import. |
| `GatewayResilienceFactSourceStub`, `MessagingResilienceFactSourceStub` | Stubs: «Not reviewed yet: Gateway Review / Messaging Review not available.» To wire the real reviews, replace the two `AddSingleton<IResilienceFactSource, …Stub>` lines in the backend `Program.cs`. |
| `ResilienceOverviewBuilder` (`shared/ResilienceOverview.cs`) | Rows, chains, worst case, findings, readiness facts and the suggested manual check. The page uses it per environment, so switching the environment never reloads. |

Production is removed three times: when the analyzer reads the configuration (production overlays are skipped and counted), in
`ResilienceReviewService.Read` (for every adapter, including future ones), and in the builder.

## What the HTTP analyzer reads

- `AddStandardResilienceHandler` (options lambda, `.Configure(...)` or a configuration section). Values not set are the handler's defaults
  and are shown as «standard handler, defaults not shown». The defaults could not be sourced from the package or the repository, so
  BirkNext does not invent them.
- `AddResilienceHandler` pipelines: retry, timeout, circuit breaker, hedging and fallback. A timeout added before the retry covers the
  whole call; one added after it is per try.
- Polly v7 `AddPolicyHandler` / `AddTransientHttpErrorPolicy`: WaitAndRetry, Retry, CircuitBreaker, AdvancedCircuitBreaker, Timeout and
  Fallback.
- `HttpClient.Timeout`.
- Values come from literals, `TimeSpan.From*`, `configuration["…"]`, `GetValue<T>`, `??`, options classes bound to appsettings (per
  environment) and constants.
- The client → service mapping uses the base address configuration key (`PaymentApi:BaseUrl` → PaymentService), else the host.
- Not read (listed as limitations): `new HttpClient()`, `AddResiliencePipeline` outside an HttpClient, names BirkNext can't resolve.

## Findings

| Kind | When |
|------|------|
| Retries stack up | Two or more hops of one path retry (the product of their tries is shown). |
| Timeout order | A per-try timeout is longer than the total; HttpClient.Timeout ends the call before the retries finish; an inner call can wait longer than the outer caller's timeout. |
| No timeout | A client has no timeout of any kind. |
| Retry on POST | A retrying client sends POST: a warning without an Idempotency-Key, information with one. |
| Consider a circuit breaker | 3 or more services call one service and a caller has no circuit breaker (a heuristic, never a warning). |

The worst-case wait of a path is computed only when every hop's timeouts and retries are known. Otherwise the page says «Can't compute: X».
Until Gateway Review is wired in, the Proxy hop is unknown, so no whole path is computed. The page still shows the part from the first
service on («From OrderService on, the wait is at most …») where that part is known.
Readiness uses the shared engine:
- no snapshot, or HTTP not read: Not ready;
- Gateway or Messaging not reviewed, values not shown, or paths not computed: Ready with limits;
- it is never greener than the details.

## Testplan

No testplan is seeded. The smoke tests are Gateway Review's «Proxy røyktest» and Messaging Review's «Meldinger røyktest». The suggested
manual check («Stopp eller forsink X …») is shown read-only on the page.

Adding it as a proposal in Teknisk testing was **skipped**. `PrepareTestFromFinding` needs a stored review run id and a new `TestCaseOrigin`
value, and that is not cheap for a page with no stored runs.

## Tests

| Where | What |
|-------|------|
| `BirkNext.Api.Tests/Services/Resilience/HttpResilienceSourceAnalyzerTests` | Standard handler with an options lambda; custom pipeline with an options class per environment; Polly v7 + HttpClient.Timeout; no resilience; mapping by key/host; production hidden; test projects ignored. |
| `BirkNext.Api.Tests/Services/Resilience/ResilienceOverviewBuilderTests` | Worst case and backoff sums; chain computed / can't compute; amplification; timeout order (inner > outer, per-try > total); no timeout, POST retry with/without key, fan-out «consider»; production; stubs; HTTP source states; readiness kinds; the review service filters production from any adapter. |
| `BirkNext.Web.Tests/Pages/ResilienceReviewPageTests` | Table columns, rows and sentence; the environment switch without another read; paths with StageChain and «can't compute»; findings; readiness «Ready with limits» and the disabled review links with their reason; no snapshot; not analysed; hidden by Feature Visibility; sidebar row follows the switch; kit-only source and term tooltips. |
| `BirkNext.Web.Tests` guards | Feature Visibility inventory (switch 30, entries 61, `ResilienceReview` gates `resilience-review`), Verktøy menu order, tool routes + readiness pill/card theory, kit `Table Stacked`. |
| `BirkNext.Web.PlaywrightTests/Tests/Workflows/ResilienceOverviewWorkflowTests` | The synthetic shop source (`journey-data/resilience-overview/`): table, production never shown, paths, findings, environment switch, no horizontal scroll at 1440/390, StableRender, screenshots. Written, not run here. |

## Infrastructure layer (known gaps, 2026-12-14)

`InfrastructureResilienceFactSource` maps Infrastructure Review's `InfraReviewResult.Resilience` (shared `InfrastructureReviewRules`, production
removed first, QA/test/development only) to facts of layer `Infrastructure`: a health probe per app, Application Gateway and Front Door origin
group (path; interval when stated — seconds between probes, or App Service's eviction minutes) and a request timeout per platform (Front Door
`response_timeout_seconds`, Application Gateway `backend_http_settings.request_timeout`, classic Front Door send/receive timeout; API Management
sets it in policies, which are not read). What Terraform does not state is a gap «not stated in Terraform» (aspect `HealthProbe` or
`TotalTimeout`), counted as the readiness limit «Not stated in Terraform» — never a pass. Analyses older than the reader say «not read».
The Terraform analyzer (Source Analysis, v7 `PlatformTimeoutAnalyzerVersion`) stores the timeouts (area «Timeout») and Application Gateway
`probe.*` (area «Health»); nothing outside Source Analysis parses Terraform. Terraform is usually its own import: the layer reads the chosen
snapshot when it holds Terraform, else the newest snapshot with Terraform (as Infrastructure Review opens). Nobody waits on a probe and a
platform is not mapped to a route, so the layer never enters a chain's worst case or the HTTP/gateway findings (`ResilienceText.Waits`); the
Paths tab lists the platform timeouts above the chains. The layer row links to Infrastructure Review (off when it is hidden in Feature
Visibility).

## Kit addition

`Table Stacked="true"`: on screens of 40rem or less, each row becomes a card and each cell shows its column name (from `data-label`). There
is a UiGallery example and a bUnit test. The Resilience table uses it, so there is no horizontal scroll at 390 px.
