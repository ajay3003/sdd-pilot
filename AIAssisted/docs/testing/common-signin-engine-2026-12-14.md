# Common sign-in engine (2026-12-14)

User request: «Build common engine» — one sign-in/credential engine for every BirkNext tool, so no page keeps its own
(outdated) Attended/Unattended rule.

## What it is

`backend/BirkNext.Api/Services/SignIn/` is the only place that signs a request for a Target Environment.

| Part | Role |
|---|---|
| `RuntimeSignInEngine` | `Check` / `CheckMode` (live state per mode), `ApplyAsync` (header + provenance or a specific block), `LeaseBearerAsync` (k6), `HeadlessReviewSignIn` (AQR), execution-run `Prepare`/`ApplyAsync`, `ChooseSignIn` / `ChooseAreaSignIn` (AQR cases), `RefusalReason` (401/403) |
| `AttendedProxyCredential` | the only door to the proxy's captured bearer (`ITransientCredentialSink`) |
| `ExecutionCredentialResolver` | client credentials / API key / attended session / unattended per-API token (moved here) |
| `UnattendedApiTokenProvider` (`IUnattendedApiTokens`) | per-API token of the validated unattended login; discards another account's token |
| `RuntimeAuthenticationResolver` | per-operation mode and live state for the selectors |
| `PerformanceApiCredential` | k6 credential: Attended lease, or engine lease for Unattended / Service credential |
| `ApiSignInSourcePages` | which page signs in to which API, read from the imported source |

Modes: Attended, Unattended, Service credential, None. The tester's mode is honoured; the engine never falls back to another
mode or identity. Production (and production-marked hosts) is blocked through `ApiEnvironmentSafetyPolicy`.

Blocked reasons (`ApiSignInBlock`) say what to do: «Unattended sign-in not validated (…)», «Blocked by Entra: …»,
«No token for /api/person: …», «Wrong account …» (token discarded), «Attended: start the Local HTTPS proxy and open <page>…»,
«No API credential … for /api/x», «Production is never signed in to: …». A 403 is reported as «403 = role, not sign-in».

## Capabilities are derived

`RuntimeSignInCapabilities.Support(kind, mode)` computes each operation's support from what it needs
(`RuntimeCredentialKind`): API credential, browser session, companion browser, observes a person, own service credentials.
The operation list in `RuntimeAuthenticationCatalog` is unchanged. Discovery («needs a person») and IQR («own service
credentials») stay NotApplicable; UI Test Automation stays Unsupported for Unattended («Not implemented yet»).

Outdated rules removed: AQR «Unattended … produces a browser session, not API credentials» (backend, `ApiReviewCapabilities`,
`ApiReviewPresentation`, `ApiReviewTargetResolver`, `ApiReviewWorkflow`, contract doc) and PTR k6 «NotApplicable».

## Tools on the engine

- AQR review: `AuthenticatedReviewGateway` signs Unattended / Service credential identities headless through the engine
  (`ReviewExecutionMode.AuthenticatedViaSignInEngine`); the page resolves live capabilities for the chosen mode.
- AQR cases (`ApiCaseDirectRunService`), Contract Testing, execution runs, Gateway Review: engine methods only.
- PTR k6: the Readiness tab has the sign-in choice; Unattended / Service credential tokens are leased per run, memory only,
  never in the script, the run record or the report; Readiness runs the same check.
- FQR (known gaps, 2026-12-14): Browser Runtime and Accessibility get their unattended browser session from the engine's
  browser-session part `RuntimeBrowserSessions` (`UnattendedRefusal`, `RunUnattendedAsync`, shared reasons); behaviour unchanged (fresh
  isolated login, only for the configured application, no fallback). Its capability text is derived.

## UI

Kit (`BirkNext.Ui`): `SignInModeChoice` (each way with live state, tooltip, disabled reason) and `ApiSignInList` (compact rows,
explanation once, count from the rows). `RuntimeAuthenticationSelector` renders `SignInModeChoice`, so every tool shows the
same choice. Both are in UiGallery.

Target Environments › Authentication › Sign-in per API:
- Unattended: «Get tokens for all APIs» asks the engine per known API (Signed in as … / Blocked: reason / No sign-in needed);
  no dedicated-browser actions.
- Attended: explanation once; one «Open page» per row with a tooltip; «Refresh status» («Reads which APIs the dedicated browser
  has used. It does not sign in.»); header count from the rows.
- Pages come from source: a page's injected services → the API path each implementation names. A page with a route
  parameter is reached by searching (Test Data term) and opening the first hit (known gaps: the hit need not be a link —
  `ApiSignInRecipes.ResultHits` ranks a link to the page, `[role=link]` in a result, a button in a result row, the row itself;
  the companion's VerifySelectors counts them, exactly ONE hit is clicked (two equal reads, no button whose name changes
  data) and the profile page is confirmed; otherwise «open the first hit by hand»); «Sign in to all remaining» opens each page
  once. No page known → no button and «No page in the application calls this API. It can't be signed in attended. Use
  Unattended or an API credential.» The name-based guess (`LikelyPage`, Endpoint Discovery page) is gone.

AQR without traffic or configured URL lists the known APIs (API areas, saved calls, earlier sessions, source pages) with
their origin, on the environment's own host, never for production.

Known gaps (2026-12-14): `KnownApiTargetSources` adds two more origins to `known-api-targets`:
- Gateway Review routes — the newest snapshot with a reviewed gateway, the routes of the gateway environment that matches the Target
  Environment's type (else the gateway's Default routes), on the environment's own host; catch-all routes are skipped; production and
  unknown gateway environments are never read (Gateway Review's own rule). Origin: «Gateway Review (route <id> in <env>, file:line)».
- OpenAPI `servers` — from Source Analysis's configuration values of the newest snapshot, only servers whose role (from the server's own
  description) matches the environment: Local/Development → local, QA/Test → test. The document's own URL; unclassified, production and
  production-marked hosts are hidden. Origin: «an OpenAPI document's servers (file servers[i]: basis)».
A Target Environment of type Production, RC, Custom or blank gets neither. AQR's «Known APIs» rows have one-click «Add as target» (kit
Button with tooltip): it asks in the kit confirm dialog, then saves the URL as the environment's API base URL (allowed REST host added) or,
for a GraphQL API, its GraphQL endpoint (allowed endpoint added) — the same fields and save as Target Environments — and assesses again.

## Guards

`RuntimeSignInEngineGuardTests`: outside `Services/SignIn/` no service reads the sign-in stores or builds an Authorization
header, except tools' own integration credentials (Azure DevOps PAT, Azure Resource Manager, Altinn test tokens, IQR packs,
a tester-pasted classification probe token, the loopback Skolenærvær stand-in), each allow-listed with its reason; no
hand-written «not supported» unattended texts remain; the capability matrix is derived.
Known gaps: outside `Services/SignIn/` only `Services/BrowserAuthentication/`, the settings controller
(`BrowserAuthenticationController`) and DI registration use `UnattendedLoginService`.

## Not done

- ~~Gateway Review routes and OpenAPI servers are not yet offered as known AQR targets~~ — done (known gaps, see above).
- ~~The status pill reads the same resolver but was not reworked.~~ — done (known gaps): the header pill (`SignInStatusLight`) asks the
  engine (`runtime-authentication/resolve`, API operations, Unattended) whether the unattended login can sign in to this environment, and
  counts APIs over the same rows as Sign-in per API (`ApiSignInRows`: attended = server list + Endpoint Discovery APIs; unattended = the
  engine's last «Get tokens for all APIs» answer, kept in memory per environment). States: «Attended · signed in» / «Attended · N APIs not
  signed in», «Unattended · validated» / «Unattended · N APIs blocked» / «Unattended · <Entra cause>», «Not connected». Short text in the
  pill, the sentence in the tooltip; the state is set once per read, and a failed rows read keeps the last rows of the same context.
