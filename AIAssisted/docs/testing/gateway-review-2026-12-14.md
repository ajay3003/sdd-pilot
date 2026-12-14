# Gateway Review — audit and design (2026-12-14)

Verktøy › **Gateway Review** (`/gateway-review`): the reverse proxy / API gateway in front of a project's APIs. The page title names the detected
gateway, e.g. «Gateway Review · M2LB Proxy (YARP)». English page; the seeded testplan and the user guide are Norwegian.

## Why

The gateway is the only door between the frontend and the services. A route that loses its policy, a destination that moves to plain http,
or a catch-all that swallows unknown paths breaks or exposes everything behind it — and none of the existing tools read it: API Quality Review
calls the APIs, Pipeline Review reads the pipelines, Dependency Review reads packages. Gateway Review reads the gateway's own configuration,
smoke-tests it in a test environment, and tells the Story closure check when a story touches it.

## Detection (extensible)

| Gateway | Detected by | Reviewed |
|---|---|---|
| YARP | a non-test `.cs` file calling `.AddReverseProxy(`; the nearest `.csproj` is the project | Yes |
| Azure API Management | `azurerm_api_management` (Terraform) / `Microsoft.ApiManagement/service` (Bicep) | **Detected, not reviewed** |
| nginx | `nginx.conf` in a path with `gateway` or `proxy` | **Detected, not reviewed** |

`GatewayKind` + `GatewayDetection(Reviewed, NotReviewedReason)` carry the kind; a new reader adds a kind and an analyzer branch. Detection runs
once at import (`IqrSourceStore.AnalyzeValidatedAsync` → `GatewaySourceAnalyzer.Analyze(workspace)`) and is stored on
`IqrSourceSnapshot.GatewayEvidence` (the archive is not kept). A snapshot analysed before Gateway Review has `null` and the page says
«analyse again»; a source without a gateway has evidence with `Gateway = null` («No gateway in this source»).

## M2LB mapping (from `Proxy/src/M2LB.Proxy.Api`, hosts redacted)

| M2LB fact | How Gateway Review reads it |
|---|---|
| `appsettings.json` + `appsettings.Development.json`, `.Qa.json`, `.Local.json`; no Production file | Environments Development, Qa, Local, each = base merged with its overlay. Production/unknown overlays are counted as hidden, never shown. |
| Six routes; the autorisasjon catch-all route overlaps the autorisasjon GraphQL route | Six rows per environment; finding **shadowed** on the narrower route. |
| `PathSet`/`PathPattern` transforms | Transforms column (Path). |
| Five clusters with active health checks `/health/ready` | Health check per route (from its cluster). |
| Policies built in a loop from `AzureAd:Schemes:{name}` (autorisasjon, person, tjeneste, hendelse, skole) | Policy names read from configuration when `AddPolicy(` takes a variable. |
| `MapReverseProxy().RequireAuthorization()` | `FallbackRequiresSignIn`: a route without its own policy is Info, not Attention. |
| `CorrelationIdTransform` replaces `X-Correlation-Id` with `TraceIdentifier` | `CorrelationReplacesCaller`: the live check passes when the gateway returns its own id. |
| `AddRequestTimeouts`, default 30 s from `Resilience:DefaultTimeoutSeconds` | `DefaultTimeout`: no «no timeout» finding. |
| CORS from `Cors:AllowedOrigins` | CORS policies; the finding fires only for any-origin + credentials. |
| VersionAggregation services (revisjon, scim-adapter) with no route | Not shown as routes (they are not proxied). |
| **Gotcha:** without a Production overlay, production runs the base config (dev hosts) | Shown as-is; the base is only shown as «Default» when there is no overlay at all. |

## Tabs

**Routes** (source only, no calls) — a row per route of the chosen environment with id, match (path/methods/hosts), cluster, destinations,
service with a link to its API area (Target Environments › Authentication › API areas), sign-in policy, transforms, timeout, retries (YARP
itself never retries: «None configured»), health check, affinity, load balancing, rate limiting, CORS, request size. Every fact shows its
`file:line` (kit `SourceRef`). Findings (`GatewayFindingRules`): `no-policy`, `http-destination` (not for local/loopback), `catch-all`,
`no-timeout`, `no-health-check`, `cors-any-credentials`, `correlation-not-forwarded`, `shadowed`. Changes since the previous import of the
same source (`GatewayChanges`): added/removed routes, policy changed (looser = Attention; anonymous < none < default < named), destination
changed, path changed.

**Checks** (live, tester-started) — `POST api/gateway-review/checks/run`. Never production: `GatewayRunSafety` refuses no environment, a
Production/RC/Custom/unknown type, a production-looking name or host, and plain HTTP except a loopback Local stand-in — on the page (Run
disabled with the reason) and again on the server. Only GET is sent (`SafeMethod`), only to the gateway host, no redirects followed. Sign-in
per API area as API Quality Review chooses it (area credential → unattended → attended session); the header value is never stored. Checks
(`GatewayCheckPlanner`, `GatewayExpectations`):

| Check | Expected |
|---|---|
| Anonymous | 401/403; an anonymous route 2xx/3xx |
| Signed in (routing) | reaches the service: not 401/404/502/503/504 |
| Access control | 403 with your own sign-in where the area needs an app role |
| Unknown path | 404 (or answered by a catch-all, not 5xx) |
| Correlation id | returned with the value sent (or the gateway's own when the source replaces it) |
| Security headers | the headers the code sets are present |
| Latency | p50/p95 over N calls; judged only against the tester's threshold (no default) |
| Robustness | 502/503/504 fast when the backend is down — only against a Local stand-in; in QA a manual case |

Each result opens its request/response in the existing CallInspector. «Frontend uses only the gateway» is read in the browser from the latest
Frontend Quality Review capture of the environment (`GatewayFrontendHosts`); without one it is «Not checked» with a link to FQR.

**Testplans** — the seeded «Proxy røyktest» («Gateway røyktest» for API Management), a tool-seeded definition built per application from the
import's gateway evidence (`ToolSeededDefinitionsAsync`, next to Messaging Review's «Meldinger røyktest»; key `gateway-review-smoke-{application}`)
and created by the shared seeding: api/seeds, ensure-on-import and System Settings › Seeded content (add-missing only, matched by stable id,
editable, not protected). GW-01..GW-04 Kritisk (anonym, tilgangskontroll,
ruting, ukjent sti), GW-05..GW-08 Høy (ytelse, robusthet — manual, korrelasjons-id, sikkerhetsheadere). Cases name their checks in
`tech.gateway-review-checks`. «Record in testplans» uses the shared `RecordReviewVerdictsAsync` (marker `gateway-review-run:{runId}`).

## Readiness

`GatewayReviewPresentation.Readiness` → shared `ReadinessEngine`: Not ready without a source, with a snapshot from before Gateway Review,
without a gateway, or with only a detected-not-reviewed gateway; Ready with limits when findings need attention, checks cannot run in the
chosen environment, or the latest run has failures. One pill + one card, never greener than the details.

## Story closure hook

- `GatewayContractFacts(GatewayName, Kind, Paths, Packages, SmokePlanName, LatestCheck)` — `GET api/gateway-review/contract-facts`
- `GatewayLatestCheck(RunId, Environment, At, Passed, Failed, Warnings, NotRun){Verdict}`
- `GatewayStoryImpact.For(facts, changedPaths, changedPackages)` → `GatewayStoryImpactResult(TouchesGateway, Reasons, Recommendation)` —
  `POST api/gateway-review/story-impact`. Example: a story that changes `M2LB.Common` → «Run Proxy røyktest in QA (Gateway Review › Checks)
  before closing the story. Latest check: …».

In the Story closure check (`IClosureGatewayFacts` › `GatewayReviewClosureFacts`, registered next to Messaging Review's hook): when
`GatewayStoryImpact.For` says the story touches the gateway (its project among the changed files, or a package it uses among the packages
Dependency Review found in them), «Automated tests» gets «Run Proxy røyktest in QA» (`tests-gateway-smoke`): Verified by a passed result
recorded in a QA testmiljø after the merge, Failed when the latest such result failed, otherwise a Limit. The latest check run is Info
(`tests-gateway-latest-check`). Results are read with `GatewaySmokeResultsAsync` (the seeded plan, or a plan of that name).

## Resilience (Gateway layer)

`GatewayResilienceFactSource : IResilienceFactSource` (backend, replaces the stub) builds the snapshot's review with `GatewayReviewBuilder`
(cached per snapshot) and gives Verktøy › Resilience one fact per environment, cluster and timeout setting (routes that share both are one
fact): the service the cluster reaches (by cluster, route or API-area name, then the destination host, as the HTTP layer maps clients), the
route's `Timeout` or the code's default request timeout as the total, the cluster's `HttpRequest:ActivityTimeout` per try (YARP's 100 s default
when unset, said in a note), no retries (YARP does not retry), 504 on a timeout, the health check as a note, file:line evidence. A named
`TimeoutPolicy` or a timeout written in code that is not a fixed duration is a gap. A gateway configured only in its base file applies in every
environment («*»). With routes read, the Paths tab starts at the routes and computes the whole Frontend › Proxy › service wait when every hop
is known; a gateway whose routes are built in code stays «not available», and the paths stay assumed. The «Open Gateway Review» link follows
Feature Visibility.

## Feature Visibility

Key `GatewayReview` (default on) in System Settings › Feature Visibility, like the other Verktøy tools. Off: no menu entry, not in All
Modules/search, and `/gateway-review` shows only «Gateway Review is turned off» with a link to Feature Visibility (nothing is read).

## Not reviewed / limits

- Azure API Management and nginx: detected, not reviewed.
- YARP routes built in code (`LoadFromMemory`, custom `IProxyConfigProvider`) are not read.
- Retries are not YARP configuration; a resilience handler in code is not read.
- Production is never shown or called; RC and custom environment types are refused for checks.
- Robustness is never exercised against QA.
