# BirkNext: GitHub support (2026-12-15)

Status: v1 built on branch `feat/github-support`, read-only, hidden by Feature Visibility «GitHub» (off by default).
Follows the audit in `birknext-github-openspec-support-audit-2026-12-15.md` (P1/P2). The OpenSpec slice is not part of this job.

## 1. What a tester gets

| Area | Azure DevOps | GitHub (v1) |
|---|---|---|
| System Settings | «Source control & work items» › Azure DevOps › Connection / Test Plans / Pipelines | › GitHub › Connection / Actions |
| Delivery Reporting import | ZIP · Azure DevOps | ZIP · Azure DevOps · GitHub (owner → repo → branch → time → commit) |
| Change Traceability | ADO work items ↔ PRs ↔ commits | GitHub issues (`#12`, «Fixes #12», links) and `AB#1234` ↔ PRs ↔ commits |
| Pipeline Review | Workflow/YAML analysis; **no run history** | Same analysis plus GitHub Actions run history (result, duration, commit) |
| Story Closure Check | ADO only | Not built: shows «Azure DevOps only» when the code is on GitHub |
| Test Plans / ADO export | ADO only | Not built: shows «Azure DevOps only» / «Kun Azure DevOps» |

The project's code provider is one switch on the GitHub Connection tab («This project's code is on GitHub»). It is stored
in `SourceControlDefaults.CodeProvider` and only counts when a GitHub connection exists, so a half-configured switch never
redirects a page. The provider is shown as a badge (`ProviderBadge`, new in BirkNext.Ui) rather than written into titles.

## 2. Provider model

- `SourceControlProvider { AzureDevOps, GitHub }` in `shared/SourceControlContracts.cs`. `SourceControlStatus` carries
  `CodeProvider` and the `GitHub` connection view, so a page can decide with a single status read.
- The ADO path (`ISourceControlConnections`, `AzureDevOpsSourceControlConnections`) is unchanged. GitHub has its own
  services under `Services/SourceControl/GitHub/`:
  - `GitHubConnectionStore` (App_Data/github)
  - `GitHubTokenSource`
  - `GitHubApiClient` (REST, read-only)
  - `GitHubSourceControlConnections` (target resolution)
  - `GitHubTraceabilityService` with the pure `GitHubTraceabilityLinker`
  - `GitHubActionsRunsService`
  - `DeliveryGitHubImportService`
- Delivery Reporting uses the same provider-neutral import model. The GitHub adapter resolves a commit and downloads that one
  commit's zipball, then hands the bytes to `DeliveryReportingImportService.PreviewAsync`, the same path ZIP and ADO imports use.
  The snapshot gets `DeliverySourceType.GitHub`, and the provenance record carries `Provider = "GitHub"` (Organization = Project = owner).
  The source identity is `repo:github/{owner/repo}@{branch}`, so it never collides with an ADO repository of the same name.
- Endpoints (all GET except where noted; none writes to GitHub):
  - `api/github/connection`: GET, plus PUT/DELETE under the integration-configuration write policy. These only change BirkNext's own settings.
  - `POST api/github/connection/validate`
  - `api/github/owners`, `api/github/repositories`, `api/github/branches`
  - `api/github/actions/runs`
  - `POST api/delivery-reporting/github/resolve` and `POST api/delivery-reporting/github/preview`
  - `POST api/implementation-traceability/github/fetch`
  - `PUT api/source-control/code-provider`

## 3. Credentials

1. **Git Credential Manager first.** The backend runs `git credential fill` for `https://github.com`:
   - `GIT_TERMINAL_PROMPT=0` and `GCM_INTERACTIVE=auto`, so GCM may show its own sign-in window but there is no console prompt.
   - 2-minute timeout, and the process tree is killed on cancel.
   - BirkNext stores no token. It asks only when a GitHub call is made (validate, import, trace, runs), never on page open.
   - Only the length of git's error output is logged.
2. **Fallback: a fine-grained PAT.** It is encrypted with Data Protection (DPAPI on Windows; purpose
   `BirkNext.SourceControl.GitHub.Pat.v1`), and the view returns only `PatStored`.
   - An empty field keeps the stored token.
   - Switching to GCM deletes it.
3. The page says which credential is in use, and after «Check connection» who it signs in as.
4. **Scopes (read-only):** Contents, Metadata, Pull requests, Issues, Actions. Nothing else is needed.
5. **No token is ever logged or shown.**
   - Error messages are built from the status code only.
   - A `Link: rel="next"` to another host is never followed with the token.

This GCM path is separate from Headless E2E's git layer, which still refuses `credential fill` (it only pushes through the user's git).

## 4. Read rules and failure states

- Pagination: GitHub's `Link` header, at most 10 pages of 100 items, and every list says `Truncated` when more existed.
- Rate limits: a 403 with `x-ratelimit-remaining: 0` or `Retry-After`, or a 429, gives «GitHub's rate limit is reached. Retry after HH:mm UTC (N min).». It is never shown as «access denied».
- 401, 403 and 404 each get a plain message. A 404 also says that GitHub hides private repositories it cannot see.
- Delivery import:
  - The commit is the latest on the branch at or before the chosen time (`commits?sha=&until=&per_page=1`), never a later one.
  - Only `zipball/{40-hex sha}` is downloaded (a branch name is refused, because a branch can move), capped at 100 MB.
- Status is never greener than the evidence:
  - An unfinished Actions run has no result and no duration («Running»/«Queued»).
  - A commit that no PR contains and whose message names nothing is **Unlinked** and listed.

## 5. Traceability link rules

| Evidence | Confidence |
|---|---|
| Closing keyword (`Fixes/Closes/Resolves #12`) in a PR title or body | Confirmed: GitHub records it |
| Closing keyword in a commit message only | Likely |
| `#12`, `owner/repo#12`, an issue/PR URL in a PR or commit | Likely |
| Issue number in a branch name (`feature/12-x`) | Likely |
| `AB#1234` (Azure Boards) in GitHub text or `ab1234` in a branch name | Likely: the Azure Boards app link itself is not read |
| Nothing names it | Missing |

- `AB#1234` is never read as GitHub issue #1234.
- References to another repository are ignored.
- OpenSpec keys (`os:`, `osc:`) are reported as «not understood» and never taken for issue numbers.
- Gaps are listed in the report:
  - Not found.
  - «is a pull request, not an issue».
  - No PR/commit.
  - N unlinked commits.
  - A merged PR that names nothing.
  - Not understood.
- Like the ADO view, the result is change provenance only. It never counts toward readiness.

## 6. GitHub-only and ADO-only

- GitHub-only: Actions run history in Pipeline Review. Pipeline Review shows no ADO run history today. Its ADO metadata is
  configuration only, so ADO runs would be a separate change.
- ADO-only:
  - Test Plans and the ADO export of manual test cases.
  - Story Closure Check.
  - Headless E2E pipelines/variable groups.
  - Work items. With the code on GitHub they stay in ADO and are linked through `AB#`.

## 7. Feature Visibility

The «GitHub» switch is off by default (`CoreFeaturesDisabledByDefault`). When it is off:

- The section looks exactly as before: no groups, and the GitHub tabs open Test Plans.
- The Delivery Reporting «GitHub» source is hidden.
- Change Traceability and Pipeline Review never show GitHub.
- The «Azure DevOps only» badges are hidden.

The backend endpoints stay available. They are read-only and need a saved connection.

## 8. Open decisions

1. **Test Plans on GitHub.** There is no equivalent today. One possible model would treat GitHub Issues as stories and record results as PR checks or
   check runs. That model needs write access, which v1 refuses. Product decision.
2. **Section id.** The id stays `azure-devops` (old links and bookmarks). Rename it to `source-control` with a redirect?
3. **Provenance record name.** It is still `DeliveryAzureDevOpsSource`, now with `Provider`. Renaming it touches stored snapshots, so it needs a migration.
4. **Azure Boards links.** `AB#` is Likely only. Reading the Azure Boards GitHub app's recorded links through ADO would make them Confirmed.
5. **One GitHub connection per machine** (like one ADO organization per feature). Per-project connections are not built.
6. **GitHub Enterprise Server.** The base address is api.github.com. A configurable host is not built.
7. **OpenSpec.** PR evidence is not yet linked to `osc:` change identities. This belongs with the OpenSpec slice and must keep
   «never auto-accept deltas».
8. **ADO run history in Pipeline Review**, for parity with GitHub Actions runs.

## 9. Tests

All tests use stand-ins and never call real GitHub or ADO:

- `GitHubApiClientTests` runs against a loopback GitHub REST stand-in. It covers:
  - Link paging, and a next link to another host never being followed.
  - Rate limits (403 with remaining 0, and 429).
  - 401, 403, 404 and 500 messages that never contain the token.
  - Commit resolution at or before the chosen time.
  - Downloading by sha only.
  - GCM faked.
- `GitHubCredentialTests`:
  - The PAT is encrypted on disk and never in the view.
  - GCM is asked only in its mode.
  - The credential helper's output is parsed.
  - The code provider keeps or clears the other defaults.
  - Target resolution.
- `GitHubTraceabilityLinkingTests` and `GitHubActionsRunsMappingTests`: pure linking and mapping, plus the source identity.
- Web: `SystemSettingsAzureDevOpsSectionTests` checks the FV switch off and on (grouped tabs, no GitHub call on open) and the «Azure DevOps only» badge.
- Playwright journeys were not written in this job. They are listed in the hand-off report.
