# Frontend Quality Review — pre-run layout audit (2026-12-13)

Question from the user (screenshot of `/frontend-quality-review`): should everything below «Run Frontend Quality Review» be above it?
Answer: yes. Everything that sets up or explains a run belongs above Run; only progress, results, history and findings belong after it.

Audited file: `AIAssisted/frontend/BirkNext.Web/Pages/FrontendQualityReview.razor` (line numbers are from before the change) and the
landing components in `Components/FrontendQuality*.razor`.

## The tester's flow

1. Choose the target and how the review signs in.
2. Choose what to check (domains, accessibility standard, engines).
3. See whether it can run, what will **not** be covered and why, and the one action that fixes each gap.
4. Choose the pages.
5. Run, then follow progress, results, history and findings.

## Problems found

| # | Problem | Where (before) |
|---|---------|----------------|
| P1 | **Run sat in the middle of the setup.** «What will be reviewed», «Authenticated review», «Review details» and «Engines» came after the Run button although they set up or explain the run. | `fqr-run-bar` at L176–187; `FrontendQualityDimensionCards` L191; `FrontendQualityAuthenticatedReview` L193–213; `fqr-details` L220–386 |
| P2 | **A run setting below Run.** The per-run «Include in this run» checkboxes were in Review details › Engines, below the Run button. | `FrontendQualityCapabilityList` inside `fqr-capabilities-disclosure`, L265–272 |
| P3 | **The fix for signed-in pages below Run.** «Sign in for review» / «Open Target Environment» was in the Authenticated review card after Run. | L193–213 |
| P4 | **The step list did not match the page.** Steps «Configure authentication», «Select quality checks», «Check readiness» were status-only and pointed to controls that were somewhere else (checks lived in Review details); the list could not open or navigate to anything. | `GuidedStepList fqr-steps` L123–131; `FrontendQualityWorkflow.Derive` |
| P5 | **Long authentication explanations.** Attended / Unattended / None each printed a full sentence, plus «Uses», «Default», reason and «Never switches…» lines, squeezed inside the Target card's «Review scope» row. | `RuntimeAuthenticationSelector` rendered in `FrontendQualityTargetSummary.ScopeControl`, L144–146 |
| P6 | **History before setup.** «Previous runs» was the first block on the page, above the setup. | `fqr-prerun-history` L92–105 |
| P7 | **Progress far from Run.** The running spinner sat at the very end of the page (after Review details), not next to the button. | `fqr-run-progress` L388–391 |
| P8 | **The same fact stated in several places.** Scope: Target card, step 1, readiness panel and Review access. Engine availability: step 3 text, readiness details, Engines list and the Technical details table. Browser evidence: «Pages and evidence», the «Browser evidence» disclosure and Technical details. | L136–175, L225–297, L299–384 |
| P9 | **What will not be covered was split.** «Review scope available: Partial» (readiness card), «Authenticated review › Current evidence» and «Review access» capability rows answered the same question in three places. | L157–168, L193–213, L228–254 |
| P10 | **Developer wording in visible text.** «Execution completed is not review complete, coverage complete or manual review complete» (step text), «strongest runtime evidence», «Engine details are under Review details». | `FrontendQualityWorkflow.Derive`; `FrontendQualityBrowserEvidencePanel` |
| P11 | **No one-line summary at Run.** The tester could not see what Run would do (how many pages, which checks, which scope) without scrolling up. | `fqr-run-bar` |

## New layout

All setup is one guided flow (kit `GuidedStepList`, the Import page pattern). A step that is fine shows a one-line summary and
**Change**; a step that needs attention opens by itself; **Done** folds an opened step again. Closed bodies stay in the page (hidden), so
nothing is lost and every control keeps its state.

1. **Target and sign-in** (`data-step=target`) — Target card (environment, URL, review scope + Change scope, target status) and a compact
   sign-in choice: Attended / Unattended / None on one line each, the long explanation in a tooltip, «Why?» for the reason.
2. **What to check** (`checks`) — «What will be reviewed» (the six domains), the accessibility standard (Change), the engines with
   «Include in this run» (open), the check list («All checks»), and the engine legend / how availability works under **Advanced**.
3. **Readiness** (`readiness`) — one place for: can it run (readiness), what each part of the site gets (Review access rows), signed-in
   pages (Authenticated review with Sign in / Open Target Environment), what is outside this review, pipeline quality gates and Technical
   details.
4. **Pages** (`pages`) — Pages to review (all captured pages / current page only), require live evidence, the page list and the
   browser evidence detail.

Then the **Run bar** (sticky at the bottom of the window while you set up): one line — «Reviews 10 pages · 6 checks · 7 engines ·
Public only» — the Run button, the reason when it is disabled, the running spinner, and a run error if the last run stopped.

After the Run bar: **Previous runs** (history). After a run, the result views (Summary, Issues, Coverage, Evidence, History) replace the
setup, unchanged.

### Moved / merged / removed

- Moved above Run: What will be reviewed, Engines (include toggles), Authenticated review, Review access, Outside this review, Pipeline
  quality gates, Technical details, Browser evidence.
- Merged: steps «Select target and scope» + «Configure authentication» → «Target and sign-in»; Review details is dissolved into steps 2–4.
- Removed from the step list: «Run frontend review» and «Review findings and actions» (the Run bar and the result views are those steps).
- Moved below Run: Previous runs (was above everything).
- Progress spinner moved into the Run bar.
- The header keeps Run and Export, as on every tool page.

No capability was removed; test ids were kept (new: `fqr-step-change`, `fqr-step-done`, `fqr-run-summary`, `fqr-engines-advanced`).
