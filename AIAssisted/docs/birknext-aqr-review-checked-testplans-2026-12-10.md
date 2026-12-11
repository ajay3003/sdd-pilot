# API Quality Review: real calls, testplan list and «Testplans checked by API review» (2026-12-10)

Two deliveries on 2026-12-10. This report says what was built, how it was verified, and what is still missing or limited.

## 1. What was built

### Batch 1 (commit a1f396d4): Real calls, the testplan list, status tooltips, no tab jump

- **Real calls: groups.**
  - Captured and saved calls are grouped *REST APIs* then *GraphQL APIs*, each with sub-groups per API: REST by first resource («Autorisasjon › users»), GraphQL by API.
  - The group is saved with the call and can be moved with *Rename, group, tag or note*.
  - Groups start **closed**; a *Show all* switch opens every group, and a search opens the groups it finds something in.
- **Real calls: noise and repeats.**
  - The application's own files (.wasm, .dll, scripts, fonts, appsettings, pages) are hidden, using the same rule as Seen in real use.
  - Repeats fold into one row («×2»).
  - *More filters* holds Read calls only, Show my resent calls, Show every repeat and Show the app's own files.
- **Edit and resend** shows the GraphQL query and variables pretty-printed.
- **Automated testplans:** a checkbox list with search, filters (*All / Selected / Ready to run / Not selected*), *Select all* / *Clear all* (acting on every page) and 10 per page.
- **HTTP status codes** (Real calls and testplan results) explain themselves on hover, for example «HTTP 401 — Not signed in: …».
- **Seen in real use:** the «not counted» line now says the app's own files and resent calls apart. It used to say «281 resent or BirkNext calls», which were mostly files.
- **Tabs no longer jump to the top.** `FocusOnPageChange` only moves focus to the heading when the page itself changes, not when `?tab=` changes.

### Batch 2: Testplans checked by API review

- **One shared rule** (`ApiReviewCaseChecks` in `shared/ApiCaseTesting.cs`, compiled into backend and web):
  - A case field **«Sjekk i API review»** names checks of Run API Quality Review: *Introspection policy*, *Nitro*, *Schema download*, *Sign-in required* (ids, labels and Norwegian aliases are accepted).
  - The rule decides whether a case is listed in Automated testplans (only when it can send a request), whether it is listed in the new tab, whether a plan gets the badge, and the verdict from a run.
- **Verdict from a review run:**
  - **Failed** when any API target failed the check (a warning counts).
  - **Passed** only when every target that should run it did, and passed.
  - Otherwise **partly checked** or **not checked**.
  - GraphQL-only checks count GraphQL targets only; *Sign-in required* counts every target.
- **Write-back on the server.** When a review run is stored (`POST api/technical-history/api-review-runs`, which the review page calls after every run), the backend records **Bestått / Feilet** on each such case:
  - in the plan's current test round, by «API Quality Review»;
  - with the environment, a summary, a link to the run and one line per target and check.
  - It runs once per run (idempotent).
  - **Partly checked is not recorded**: an API that was not checked never gets a pass.
  - Testplaner, Testgjennomføring and the Testrapport show these results like any other.
- **New tab «Testplans checked by API review»** on API Quality Review:
  - each case shows its recorded result, its checks (with tooltips) and what the latest stored run showed per API, with a link to the run;
  - search, filters (*Failed / Not recorded / Archived*) and pages.
- **Badge «Sjekkes av API review»** in Testplaner, next to «Automatisert».
- **Archived and deleted plans:**
  - archived plans are listed **disabled with the reason** in both Automated testplans and the new tab: never selected, never run, never written to;
  - deleted plans are not listed;
  - *Run* re-checks the plan in the backend and refuses a plan archived meanwhile (409 with the reason).
- **Seeded US 52854** («GraphQL-eksponering utenfor Local»):
  - cases 1–4 name their checks (GQX-01 Nitro, GQX-02 Introspection policy, GQX-03 Schema download, GQX-04 all three);
  - case 5 stays an automated case;
  - case 6 is manual.
- **User guide:**
  - new section `#aqr-review-checked`;
  - updated sections Automated testplans and Real calls;
  - a badge paragraph in Testplaner;
  - what Run API Quality Review does;
  - the Seen in real use counts.

### Batch 3: tooltips, arrows, moves ask first, one Testtype field, kit components

- **Tooltips**: each check in «Testplans checked by API review» says what it checks (`ApiReviewCaseChecks.Describe`); refresh, run link, case id and the captured count in Automated testplans have titles.
- **Arrows always collapse**: in Manuell/Teknisk testing (suites and test groups) a group holding the selected case is opened once, after that the arrow wins; in Real calls the arrow closes a group while searching.
- **Every move between Manuell testing and Teknisk testing asks first** (`MoveConfirmation`): step, case, «Flytt alle», testplan kind, scenario and «Flytt tilbake», user story/requirement tag. «Avbryt» moves nothing.
- **One Testtype field** (option 1): «Scenariotype» is no longer a second field in the case form or «Nytt testtilfelle». Older Integration / End-to-end types show as Testnivå. Norwegian help (title) on Testform, Testtype, Testnivå, Utførelse and Prioritet.
- **Kit components** (BirkNext.Ui): `EnumSelect` (generic select with label and help) used by `TestTypeSelect` / `TestLevelSelect`; `Pagination` (Previous / where / Next) used by Automated testplans, «Testplans checked by API review» and Performance Test Review.

Performance Test Review (same day) is reported in `birknext-ptr-real-calls-reuse-delivery-2026-12-10.md`.

## 2. Verification

| Level | Result |
|---|---|
| Web (bUnit), full suite after batch 1 | 11 074 passed; 1 old test expected the old footer text and was updated (then 11/11 in its class) |
| Web, filtered (Real calls, testplans, review tab, badge, guide, UI template) after batch 2 | 133 / 133 passed |
| Backend: grouping, saved calls, review, proxy (batch 1) | 574 / 574 passed |
| Backend: shared rule, write-back, archived/deleted, endpoint, Run refusal, seeded plan (batch 2) | 17 / 17 passed |
| Playwright batch 1: Real calls (7 journeys), review tab-scroll, automated testplan | passed |
| Playwright batch 2: new journey (badge → stored run → Bestått → tab → archived disabled in both tabs) plus the AQR journeys | see the final status line below |

## 3. Gaps and limitations

1. **Existing copies of the seeded US 52854 plan do not have the check names yet.** Press *Hent på nytt fra BirkNext* on the plan in Testplaner. Until then cases 1–4 stay in Automated testplans and nothing is recorded.
2. **Case 5 of US 52854 has no GraphQL query.** It stays in Automated testplans as «1 API case · 0 with a real call» and cannot run until «GraphQL-spørring» is filled in. No query was invented for the seed; a captured `GetOperations` call can supply it.
3. **Your last run covered 3 of the 5 modules.** Only Autorisasjon REST, Autorisasjon GraphQL and Person GraphQL were API targets; Tjeneste, Hendelse and Skole were not checked. All five, directly and through the Proxy, must be API targets for a full verdict.
4. **Nitro and schema download only run with *GraphQL developer tools: Only in Local*** (runtime security expectations), on a client that sends the expectation, and never in production. Without it the case is «partly / not checked».
5. **A signed-in identity is needed per target.** An anonymous 401/403 counts as not tested. Your run had 2 of 3 targets signed in.
6. **Automated testplans case runs (its *Run* button) still do not reach Testplaner status or the Testrapport.** They stay in their own store (`testplan-api-case-runs.json`) and that tab. Only the review-checked cases are recorded in the testplan. This is a pre-existing gap and an obvious next step.
7. **Write-back needs the project.** A run stored without a project key (no project selected) records nothing.
8. **Verdicts are per run, not per environment matrix.** A QA run and a Dev run each record a result; the case shows the newest. There is no «passed in Dev and QA» roll-up.
9. **A partly checked case is never recorded.** The tab shows it, but Testplaner keeps the earlier result (or «Ikke kjørt»), by design.
10. **The new tab judges against the latest stored run of the selected environment only.** Older runs are reachable through the run link and history.
11. **Recorded results live in the plan's current round.** Starting a new test round leaves the cases «Ikke kjørt» until the next review run.
12. **The check list is fixed in code** (four checks). Other review checks (CORS, security headers, error format, compression) cannot be named yet; they show as «not a check of API Quality Review».
13. **English vs Norwegian.** The tab and the archived tooltip are English (API Quality Review is English). The badge and the case field are Norwegian (Teknisk testing). The archived tooltip was proposed in Norwegian in chat and shipped in English for consistency with the page.
14. **The badge is only on the Testplaner list.** It is not in the Planlegg og klargjør header or the Testrapport header, which show «By: API Quality Review» on each result instead.
15. **The Playwright journey stores a review report through the API.** It does not drive a live review against a GraphQL stand-in, so the engine's own Nitro/SDL probing is covered by backend tests only.
16. **The tab-scroll check:** after a click on a shorter tab the page may move up a little (it got shorter). The test asserts focus stays on the tab and the page does not return to the top.
