# Change Review — one page for document changes (2026-12-06)

Commit `e0bc9c5a` (pushed to ado and origin, branch `feature/openspec-isolated-route`). Follows on from the DPIA Explorer and risk engine (`c8213c70`, `80e8f9e8`).

## Why

Explorers only *show* documents. Reviewing what changed between imports (detect, propose, decide, new baseline) happens on one separate page for all of them, never inside an explorer. The user decided this on 2026-12-06.

## What was built

**The page:** `/change-review`, in English. It is listed under Specifications & Planning and under Architecture → Governance & environments. The styling follows the DPIA Explorer (gradient summary bar, KPI tiles, chips, tabs, cards), with a Detect → Propose → Decide → Baseline stepper.

**Detect:**
- Covers the specification, plan, tasks, data model and constitution of the chosen application.
- A document is identified by its logical key (role + project + stable path, the same identity the revision history uses). A version is identified by its content fingerprint.
- A document is listed when its current version differs from the reviewed one.
- The first version of a document is its **silent baseline**: a first import never asks for a review.
- DPIA documents are compared with a reviewed copy (`App_Data/dpia/{project}.reviewed.json`). That copy is written silently on the first import that reads DPIA documents.

**Propose:**
- *What changed* shows:
  - changed sections (by heading) and ids (FR/NFR/US/SC/AC/PV/DP/T001 …), with the removed and added lines;
  - lines added and removed.
- Whitespace and moved lines are not changes. Headings inside code fences are not sections.
- *What to check* lists the testplan cases that have a source passage in the document, or that were written from a scenario in it. A case that waits for a decision in its testplan is marked *Needs a decision*, with a link into the testplan (`area=prepare&case=`).
- For a DPIA it shows:
  - risks added, removed or rescored (higher or lower);
  - reworded measures and scenarios;
  - source evidence that weakened or strengthened;
  - changed findings and open questions.

**Decide / Baseline:**
- *Accept as reviewed* needs the configuration-write permission (the same policy as changing a testplan). Without it the page is read-only.
- Accepted versions are stored in `App_Data/change-review/{project}.json`. A DPIA accept moves the reviewed copy forward.
- Nothing in the documents or the testplans is changed. A testplan case keeps its own source-change decision.

**Other changes:**
- *Change Review* switch in System Settings → Feature visibility (`ChangeReview`, on by default), wired in all 6 places.
- Nav row and documentation catalog entry.
- User guide section `#change-review`, linked from the explorers' introduction.

**API** (`api/change-review`):
- `GET baselines`
- `POST accept`
- `GET cases?path=`
- `GET dpia`
- `POST dpia/accept`

**Code:**
- `shared/ChangeReviewContracts.cs` (contracts + `DpiaChanges.Compare/Fingerprint`)
- `ChangeReviewStore`
- `ChangeReviewController`
- `DpiaSourceStore` reviewed baseline
- `DocumentChangeDiff`
- `ChangeReviewPresentation`
- `Pages/ChangeReview.razor(.css)`

## Tests (run one type at a time, after the push)

| Type | Result |
|---|---|
| New/targeted backend (`ChangeReviewStoreTests` + DPIA reader/engine) | **48 passed, 0 failed** |
| New/targeted web (Change Review, feature visibility, nav, DPIA, catalogs, guide) | **153 passed, 0 failed** (11 of them new Change Review tests) |
| **Web, full suite** | **10,405 passed, 1 failed, 2 skipped** (10,408) |
| **Backend, full suite (6 shards, 1 thread)** | shards g1–g5: **6,507 passed, 11 failed, 20 skipped** (6,538). Shard g6 (tests outside `Services.*`) **did not run**: Claude Code stopped it because the machine was critically low on memory |
| Browser (isolated, Playwright) | **not run** in this delivery (memory) |
| Playwright workflow tests (`scripts/run-workflow-tests.ps1`) | **not run** (memory) |
| Real-project acceptance (`BirkNext.RealProjectAcceptance`) | **not run** (memory) |

**Failures, none caused by this delivery:**
- **Web:** `TestOverviewInteractionInventoryTests.Testoversikt_test_id_inventory_must_be_updated_when_controls_are_added`. This is the known failure from `d970608a` (`mto-choose-module`).
- **Backend, 10 source-scanning tests:** SourceAnalysis ×7, AzureReadOnlyBoundary ×2, PipelineReview ×1. They fail in under 1 ms with `DirectoryNotFoundException …\AIAssisted\BirkNext.Api\Services\…`. They resolve source paths relative to the normal `bin\Debug` layout, but this run used `bin/odc` because the user's BirkNext on :5000 locks `bin\Debug`. This is a known harness limit; they need a clean worktree with a normal build.
- **Backend, `ApiReviewEngineTests.CI_DEF_3_the_connect_callback_lets_an_allowed_host_through`:** a known timing/network-sensitive test (Unreachable after 76 s under load).

## Limitations

- Change Review compares the document versions the **browser session** holds (the workspace's revisions). A document whose earlier version was imported before it was tracked has only one version and is never listed.
- The comparison is by section heading and by id. A renamed heading reads as one section removed and one added. A renamed file is a different document (continuity is not guessed, as in the revision history).
- Ids are recognised by a fixed pattern (FR/NFR/US/SC/AC/PV/DP/SI/REQ/BR/EP/CR/TC/UC-n, T001). Other id styles show only as section changes.
- *What to check* matches testplan cases by document path (source passages and scenario owner). Cases linked only through a requirement id, without a path, are not found.
- The DPIA comparison keeps one reviewed copy per project, not a history of DPIA versions. «Reviewed at» on a DPIA that nobody has accepted yet shows the time of the first import (the silent baseline).
- Accepting is per document. There is no «accept all».
- The page has bUnit tests only. It has not been checked in a real browser or against real M2LB reimports.

## Gaps / remaining

1. Backend shard g6, the isolated browser suite, the Playwright workflow tests and real-project acceptance still need to run. Run them one at a time when memory allows (the run was stopped for low memory, so it was not restarted automatically).
2. Run the 10 source-scanning backend tests in a clean worktree with a normal `bin\Debug` build.
3. A browser walkthrough of `/change-review` after a real M2LB reimport with a changed spec and DPIA.
4. **Next task (queued by the user):** an engine that rewrites the seeded developer testplan's technical tests into human-readable tests following fixed patterns.
5. Known open browser failures from before: `TECH_B`, `TECH_B13_B68`, `XWS`, `CASE_02`. See `dpia-explorer-and-risk-engine-2026-12-06.md`.
