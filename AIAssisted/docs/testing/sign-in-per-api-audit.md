# Sign-in per API — audit and «Open in dedicated browser» (2026-12-13)

User: «After opening dedicated browser I have to go to /person and search for child. Can't we open the dedicated browser
directly with /person and Anand as search criteria so that we don't have to check sign-ins manually?»

Paths below are relative to `AIAssisted/`.

## 1. How it worked before this change

| Part | Where | What it does |
|---|---|---|
| Dedicated browser | `backend/BirkNext.Api/Services/LocalHttpsProxy/LocalHttpsProxyService.cs:393` (`LaunchEdgeAsync`), `:524` (`BuildEdgeArguments`), `:512` (profile) | Starts `msedge.exe` with `--proxy-server=127.0.0.1:{port}`, a bypass list for the BirkNext backend, its own profile `%LOCALAPPDATA%\BirkNext\LocalHttpsProxyEdgeProfile`, `--load-extension` (Browser Companion), start URL = the Target Environment URL. `ProxyEdgeProcess` owns only its own process handle. |
| Companion in it | `backend/.../LocalHttpsProxy/DedicatedCompanionProvisioner.cs:53` (`Prepare`), `:129`, `:286` (policy check) | A copy of `browser-companion/` per build with a launch token and the one approved origin; stops if Edge policy blocks extensions (`PolicyBlocked`). |
| Who is signed in | `backend/.../LocalHttpsProxy/TransientAuthenticatedApiContextStore.cs:37` (`Store`), `:140` (`Area`), `:78` (`AreaSignIns`) | The proxy keeps the bearer per API area (`host/api/<name>`, first two path segments), only after a 2xx, in memory, zeroed on wipe (`:233`). |
| Refused | `TransientAuthenticatedApiContextStore.cs:83` (`NoteRefused`), `backend/.../ApiQuality/ApiCaseDirectRunService.cs:220` | A run answered 401 marks the area «Refused (401)». |
| Overview | `backend/.../LocalHttpsProxy/ApiSignInOverview.cs:13` (`Build`), `:85` (`PageOf`) | One line per area: Signed in / Expired / Not signed in / Refused / No sign-in needed, the page that called it (Referer) and the operations. |
| Known APIs | `frontend/BirkNext.Web/Services/AuthenticationWorkflow.cs:212` (`AllApis`) | Adds APIs Endpoint Discovery knows (likely page `https://host/<name>`). |
| What to do | `shared/LocalHttpsProxyContracts.cs:1000` (`ApiSignInActions.Pick/Text`) | «On /person: search (searchBarn)». |
| UI | `frontend/BirkNext.Web/Components/AuthenticationWorkflowPanel.razor:59` (Check sign-ins), `:112` (Copy) | Copy the page address; do it by hand in the dedicated tab; press **Check sign-ins**. |
| Polling | `frontend/BirkNext.Web/Components/FrontendAnalysisSettings.razor:3081` | None: loaded once per profile/session, otherwise only on **Check sign-ins**. |

## 2. M2LB's /person (read from `testdata/M2LB.zip`, read-only)

- `/person` is `Modules/Person/Pages/BarnSearchPage.razor`: **no query-string parameter** (no `SupplyParameterFromQuery`), so
  `/person?search=Anand` is not possible without an M2LB change.
- The child search is `Shared/Components/PersonSearchComponent.razor`: `<input type="text" placeholder="Søk i systemet..."
  aria-label="Søk etter barn med navn eller barn-ID" @oninput=…>`; 300 ms debounce → `PersonService.SearchAsync` → GraphQL
  `SearchBarn` on `/api/person/graphql` (name ≥ 2 characters or BirkId). That call is what gives the tab its Person sign-in.
- `/person` also has a list filter (`input[type=search]`, `SearchInput.razor`), so «the search box» must be chosen precisely.

## 3. Gaps and risks found

| # | Finding | Severity | Status |
|---|---|---|---|
| G1 | Each API sign-in needed a manual page visit + search + **Check sign-ins**; nothing polled. | Usability | **Fixed** (one click + automatic checks). |
| G2 | `PageOf` dropped a Referer of `/` (start page), so APIs called from the start page had no page to open. | Correctness | **Fixed** (`ApiSignInOverview.cs:85`). |
| G3 | Companion commands are only handed out when the companion reports exactly ONE live page (`BrowserCompanionService.cs:188`); with two tabs a command waits and expires after 45 s (`BrowserCompanionService.Automation.cs:20`). | Correctness | **Fixed** 2026-12-13 (see §6): commands are delivered to the page they are bound to, the opener finds the signed-in tab, else opens a new tab. |
| G4 | `Refusals` (`TransientAuthenticatedApiContextStore.cs:88`) are per profile, not per context fingerprint; they are cleared on `Invalidate` (`:105`). A changed environment could briefly show an old «Refused (401)». | Low | **Fixed** 2026-12-13 (see §6): kept per profile + context fingerprint, dropped on an environment change; the panel drops a list of another environment/session. |
| G5 | Tokens never leave the proxy store: `ApiSignInArea` has no token; the new open request carries ids, a path and a search term only. | Security | Confirmed. |
| G6 | Fail-closed: automation only for Local/Development/QA/Test/RC (`CriticalE2EEnvironmentPolicy`), only on the approved origin, only through a paired companion; no CDP is used, so Edge's `RemoteDebuggingAllowed=0` policy is irrelevant. | Security | Confirmed; the new opener re-checks all of them. |

## 4. What was built

- **Data, not code per API** — `shared/ApiSignInAssistContracts.cs:60` (`ApiSignInRecipes.For`): page = the operation's page, else
  the area's page; *search* when the operation's verb is search (e.g. `searchBarn`). Route and term are validated (`:79`, `:84`:
  same-origin path only, 2–80 characters, no control characters).
- **Search term from Test Data** — `frontend/BirkNext.Web/Services/ApiSignInAssist.cs:26` (`ApiSignInSearchTerms.Choose`): the
  environment's own dataset first, then one whose label names the environment type (QA), then the one with most children; first
  ordinary child → its surname (`qa-testbarn` «M2LB Ajaybarn Anand» → «Anand»). Shown above the list with its source; editable.
- **Opening** — `backend/BirkNext.Api/Services/LocalHttpsProxy/ApiSignInOpener.cs:31`, `POST /api/local-https-proxy/sign-in-areas/open`:
  Browser Companion `Navigate` (same tab) → wait for the page → `WaitForVisible` + `Fill` on the first single match of the search
  box candidates (aria-label «Søk etter…» first). No Enter, no click, no credentials. Refusals (nothing sent): proxy not running for
  this session, environment not automatable, no dedicated browser, companion not connected, unsafe route/term. (Several tabs: see §6.)
- **Automatic checks** — `ApiSignInAssist.cs:68` (`Decide`), `:156` (`WatchAsync`): every 2.5 s, up to 60 s, stops when all asked
  APIs are signed in, when the tester leaves the Authentication tab or changes environment, or on dispose. Also started by **Copy**.
  **Check sign-ins** stays as a fallback.
- **Default term «Anand»** (user decision) — `ApiSignInSearchTerms.Default`: used before Test Data loads and when Test Data has no test
  child; Test Data's `qa-testbarn` gives the same value. Shown and editable. Typing it fires M2LB's `@oninput` (debounced search), so
  no Enter is needed; the companion's Fill sends `input` and `change`.
- **Opening /person alone** may already sign in Person when the caseworker has accessible children (the page calls GetBarn on
  load); the automatic check picks that up too.
- **UI** — `AuthenticationWorkflowPanel.razor`: each API that BirkNext can open has a kit **Alert (Info)** box (token colours,
  contrast 7.1:1 light, 12.2:1 dark) with the title «BirkNext opens /person and searches for «Anand»», a «Search: Anand» Tag with
  Copy and Change, what BirkNext does / what the tester does (only MFA if asked) / that the check is automatic, the
  «Open in dedicated browser» button with progress, and the fallback «If the automatic search can't run: search for «Anand» on
  /person yourself». After sign-in the box goes and «Waiting for /api/person… signed in ✓» stays. «Sign in to all remaining (N)».

## 5. Automatic vs manual

| Automatic | Still manual |
|---|---|
| Opening the API's page in the signed-in dedicated tab; typing the Test Data term in the search box; re-checking sign-ins. | Signing in (password/MFA) if the application asks; anything when the companion is not connected (then: Copy, do it, checks still run); actions other than a page load or search. |

## 6. G3 and G4 fixed (2026-12-13, user: «fix»)

**G3 — several tabs of the application.**

- *Delivery* — `BrowserCompanionService.cs` (`Heartbeat`) and `BrowserCompanionService.Automation.cs` (`ClaimNextCommand`): a queued command is
  handed out when the live page it was bound to at dispatch is open, however many other tabs are open; with that page gone it is never re-aimed
  and expires as before. Dispatch is unchanged: a command that names no page still needs exactly one open page.
- *Which tab* — `ApiSignInOpener.ChooseTab`, among the live pages of the Target Environment's own origin only (a tab of another origin is never a
  candidate; the companion does not even report unapproved origins):
  1. the tabs whose calls carried a sign-in the proxy holds — the extension reports per tab the API areas it answered **2xx** for
     (`content.js` `apiAreasCalled`, from the page's own resource timing: host + first two path segments, never a query, header, body, token or
     storage value), kept per tab across reloads (`BrowserCompanionLivePage.ApiAreas`); a tab without the sign-in gets 401 from those APIs, so
     it never matches;
  2. among those (or among all when none shows it): the tab BirkNext used for the previous sign-in in this proxy session («Sign in to all
     remaining» stays in one tab), the only tab, or the tab the tester switched to last (`chrome.tabs.onActivated`, `ActivatedAt`; a tie is no answer);
  3. none can be told apart, or no page of the application is open → **new tab**: `CompanionActionKind.OpenTab` (capability `open-tab`) opens
     the path on the approved origin in a new tab of the dedicated browser (`background.js` `openTab`); no open tab is touched. Same gates as every
     command (environment, non-production, approved origin, plain same-origin path, single-use id). An older companion without `open-tab` gets a
     refusal that says what to do (use the application once in the signed-in tab, or reload the companion).
- All fail-closed checks stay: proxy session of this environment/session/context, environment allow-list, dedicated browser in use, paired and
  connected companion, approved origin (opener, dispatch, extension).
- *Texts* — «close all but the one you signed in with» is gone. The Info box says other tabs can stay open and that BirkNext opens a new tab when
  it can't tell; a page opened in a new tab says «… in a new tab — waiting for /api/person…».
- *Other companion commands* — Critical E2E runs, element pick and selector verification still START only with exactly one page open (they are
  bound to that page; choosing a tab for a click-driving run is deliberately not automatic). They benefit from the delivery fix: a tab opened
  while a run or pick is in flight no longer stalls its commands until they expire.

**G4 — «Refused (401)» per environment context.** `TransientAuthenticatedApiContextStore`: refusals are keyed `profile|fingerprint|area`;
`Refusals(profile, fingerprint)` returns only that context's; a sign-in or refusal under a new context drops the profile's older ones; `Invalidate`
(proxy stop, session end) clears them as before. `ApiCaseDirectRunService` holds cases only on a refusal of the same context. The Authentication
panel keys its list by environment + proxy session + fingerprint, clears it when that changes and drops a late answer for the previous key.

Tests: backend `ApiSignInOpenerTests` (tab choice 0/1/several, signed-in tab beats the last-used one, other origin ignored, new-tab fallback,
previous-sign-in tab), `BrowserCompanionSeveralTabsTests` (delivery with two tabs, closed page not re-aimed, OpenTab gates, API areas per tab),
`ApiSignInOverviewTests` (refusals per fingerprint, dropped on change); extension `background.test.mjs` (API areas, activation, OpenTab); bUnit
`ApiSignInOpenPanelTests` (texts, new tab, refusal); Playwright `SignInPerApiStandInTests` (two tabs in the dedicated browser — the one click
searches in the signed-in tab; after an environment change no stale «Refused (401)»), local stand-in only.

Tests: `backend/BirkNext.Api.Tests/Services/LocalHttpsProxy/ApiSignInOpenerTests.cs`,
`frontend/BirkNext.Web.Tests/Services/ApiSignInAssistTests.cs`, `frontend/BirkNext.Web.Tests/Components/ApiSignInOpenPanelTests.cs`,
Playwright `frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/SignInPerApiStandInTests.cs` (local stand-in, not M2LB QA).

## 7. Known APIs listed before first use (2026-12-13, user: «In the older version we had /person in Check sign-ins. How is it handled now?»)

**Finding (G7, Correctness).** `LocalHttpsProxyController.SignInAreas` built the list from
`proxy.ObservedCallsForProfile(profile, fingerprint).Calls` only, so an API was listed only after the dedicated browser had called it in the
current environment context. After a restart, a new proxy session or a changed fingerprint only the start page's API (Autorisasjon) was there;
Person (`/api/person/graphql`, `SearchBarn` on /person) — and with it «Open in dedicated browser» and «Sign in to all remaining» — was missing
until the tester went to /person by hand, which the assist exists to avoid. The frontend added Endpoint Discovery's APIs, but only when Endpoint
Discovery had run for the environment.

**Fix.**

- `backend/BirkNext.Api/Services/LocalHttpsProxy/ApiSignInKnownApis.cs` (singleton): the APIs the application is known to call, per environment,
  from (1) its API areas (`ApiAreaStore`; supported areas with a person's sign-in → needs a sign-in, `None` → no sign-in needed; areas that are not
  supported or only use an API credential are not listed by their definition), (2) the saved «Real calls» (`SavedCallStore`) and (3) the calls the
  dedicated browser made in earlier contexts of the same environment (memory only: area, page, operation names; no header, body, value or token).
  With a Target Environment address, only its host (an earlier address is not listed again).
- Seed data: `m2lb-api-areas.json` gives Person `page: /person` and `operation: SearchBarn` (new optional `ApiAreaDefinition.Page/Operation`); an
  environment seeded before gets them from the seed unless a person edited the area.
- `ApiSignInOverview.Build(…, known)`: a known API that this context has not called is listed with state `NotSignedIn`, `NotUsedYet = true` and
  `KnownFrom`, advice «Not used yet in this session (known from …) …», its page and operations (Calls = 0), so the action is «On /person: search —
  the application then calls SearchBarn» and `ApiSignInRecipes.For` gives /person + search. A known area that needs no sign-in is
  `NoSignInNeeded` and is never remaining. A seen API keeps its state; it only gains a page and operations it lacked.
- G4 kept: known APIs bring a page and operations only, never a sign-in or a refusal; those still come from the store for this context only.
- Same list everywhere: the `sign-in-areas` endpoint (Authentication panel, API Quality Review › Automated testplans) and
  `ApiCaseDirectRunService.Known` (the held case's note) both pass the known APIs. The header pill's next step is built from the prerequisite
  model (`AuthenticationReadinessPresentation`) and counts no APIs; `SignInNextStep` shows the pill's step, so neither can disagree with the list.
- UI: the line's state tag says «Not used yet» (tooltip: known from where, and that runs are refused until it is used); the API Quality Review
  plans panel says the same. Kit components only.

Tests: `ApiSignInOverviewTests` (known areas before first use; only sign-in areas remaining; a called known API is signed in; saved calls and
earlier sessions known without their sign-in or refusal; another environment's calls and an earlier address left out), bUnit
`ApiSignInOpenPanelTests.Person_is_offered_before_first_use_when_only_Autorisasjon_has_been_seen`, Playwright `SignInPerApiStandInTests` (after
the environment change the fresh proxy session lists Person «Not used yet» with /person + the Test Data term before /person is visited; local
stand-in only).
