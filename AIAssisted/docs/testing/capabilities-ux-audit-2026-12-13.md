# Frontend Testing Capabilities UX audit — 2026-12-13

Trigger: a screenshot of System Settings › Connections & engines › Frontend Testing Capabilities. The user asked: «This page also needs an overhaul like System Diagnostics (use BirkNext.Ui — add more components in BirkNext.Ui if missing). See System Diagnostics… maybe Frontend Testing Capabilities can have a similar UI?» Reference: the Diagnostics overhaul (583e5573, 448b1699, `docs/testing/diagnostics-ux-audit-2026-12-13.md`).

## What the page was

| Part | Problem |
|---|---|
| Summary | A plain-text line, «5 available · 0 need setup · 0 unavailable · 2 set up per target», with no tone or icon. «Refresh local capabilities» sat alone at the far right of the toolbar. |
| «What needs setup» | A second list of the same problem rows, above the groups. |
| Groups | `<section>` with an `h3`. They could not be collapsed, so every healthy group took full height. |
| Capability | A large bordered `article` per capability (`ftc-item`): name, description, a `dl` of «Used by» / «Why», and the state as small grey text at the far right (`ftc-state`). The only colour was a 3 px left border. The name and the state were the width of the card apart. |
| Names | «Browser DOM (Playwright)», «Passive security scanner (OWASP ZAP)»: the plain name and the technical name ran together. |
| Next action | Sometimes a link, sometimes plain text («Next: Turn it on under Technical details»). |
| Honesty | «Available» was green even when the active Target Environment had none of the capability's review methods switched on. Frontend Quality Review then reports the engine unavailable for that target, and the readiness engine (bec080d1) counts that as a limit. |
| Browser automation diagnostic | A separate `settings-card` after the list: an `h3`, a five-line paragraph, a raw `<select>`, raw `<button>`s. It looked like part of the capability list. |
| UI kit | Page-local CSS (`.ftc-*`, 22 rules in SystemSettings.razor.css); 3 raw buttons in the diagnostic card. |

## The redesign

It follows the same pattern as the Diagnostics pages. It lives in a new component, `Components/Admin/FrontendTestingCapabilitiesPanel.razor`, so `SystemSettings.razor` only passes data in.

- **Summary:** a kit `StatusSummary`. `FrontendTestingCapabilitiesPresentation.Describe` computes the headline from the row counts only, so it can never contradict the rows:
  - «All 5 local capabilities available · 2 set up per target» (Passed)
  - «3 of 5 local capabilities available — 1 needs setup, 1 unavailable · 2 set up per target» (Failed: a runtime is missing)
  - «All 5 local capabilities available · 1 not configured for the active target · 2 set up per target»
  - «Local capabilities could not be read — nothing is claimed available» (Unavailable)
  - «Checking local capabilities…» before the first answer. No groups render until then, so nothing opens and then closes again.

  Count tags follow: «5 available», «1 needs setup», «1 unavailable», «1 not detected or not allowed», «1 not configured for the active target», «2 set up per target». Each has a tooltip. «Refresh local capabilities» is a kit Button **under the counts**, using the new `StatusSummary.ActionsBelow`, with a tooltip saying that no target is contacted. During a refresh the earlier rows stay and the button shows busy (no flicker).
- **Groups:** one full-width kit `Details` per group. A group with a problem (Warning, Failed, Unavailable) is open. A healthy group is closed and shows a one-line summary («Available», «2 available», «Set up per target»). A group the person opens or closes stays that way (`OpenChanged="v => _open[group] = v"`).
- **Rows:** a kit `CheckRow` per capability:
  - the plain name with the technical name under it (Browser DOM / Playwright; Lab performance measurement / Lighthouse (Node + Chromium/CDP); Accessibility rules / axe-core; Passive security scanner / OWASP ZAP (container); Public HTTP client / HttpClient in BirkNext.Api; Authenticated session / Local HTTPS proxy / dedicated Edge; Browser Companion / Browser extension);
  - the description as the value line;
  - «Why» as the detail line;
  - «Used by» as neutral kit tags;
  - the fix as a small kit Button.

  The fix is one of these:
  - a link (Target Environments → Authentication / Browser Discovery, Frontend Review Engines);
  - Refresh;
  - «Turn on under Technical details», which opens Technical details.
- **State → tone** (the same tones and icons as Diagnostics, from `CheckStateStyle`):

  | Capability state | Kit state | Words | Why this tone |
  |---|---|---|---|
  | Available | Passed | Available | Ready on this installation |
  | Available, but the active target has none of its review methods on | Info | Available here · not configured for &lt;target&gt; | Status honesty: FQR reports it unavailable for that target. Links to Frontend Review Engines. |
  | Requires setup | Warning | Needs setup | Supported but switched off: something to do |
  | Unavailable | Failed | Unavailable | The check ran and the local runtime is missing. A real negative, not an unread value. |
  | Not supported | Unavailable | Not allowed | Installation policy; not a fault |
  | Not detected | Unavailable | Not detected | The status could not be read; not a failure |
  | Target dependent | Info | Set up per target | Shown in Target Environments; links there |

- **Collapsed at the bottom:** «How to read this page» (kit Details, a `dl`) and «Technical details». Technical details holds the layer legend, the Frontend Review Engines link and `FrontendQualityEngineSettings`. It opens in edit mode, as before, because the installation switches live there. A person's own toggle is kept for that mode.
- **Developer diagnostic:** last, closed, with a wrench icon and a tooltip. It holds `BrowserAutomationDiagnosticCard`, the only place where the card appears:
  - The Details summary is now the title, and the `h3` is gone.
  - One plain line says what it does. The full explanation is behind a quiet «What it does» disclosure; its words are unchanged and still tested.
  - The target is a kit `Select`.
  - Run, Cancel, Copy and «Go to Headless Authentication Diagnostic» are kit `Button`s. Run's tooltip gives the disabled reason, which also stays in the line under it.
  - The result opens with a kit `CheckList`: one row per browser mode, with its result in the Diagnostics tones (ready → Passed, info → Info, warning → Warning, muted → Not run, attention → Failed). The stage-by-stage evidence follows as before.
  - No confirmation was added before Run. The diagnostic changes nothing: it opens and closes its own Edge window and says so while running. A confirmation would also change the tested Run behaviour.

## Kit additions (BirkNext.Ui)

- `CheckRow.Tags` / `TagsLabel` / `TagsTooltip` show short neutral kit Tags in a named list under the value, with an optional visible label such as «Used by».
- `CheckRow.Actions` adds the row's own fix (a link or a small button) after the detail line.

  Both wrap inside the value cell, so a row with many tags never overlaps its status.
- `StatusSummary.ActionsBelow` places the actions under the counts, beside the headline, instead of at the far end of a wide box.
- All three are in UiGallery (the capability rows and a Refresh summary). bUnit tests: `CheckListTests`.

## Performance Test Engines — follow-up

The sibling page (`PerformanceTestEngineStatus.razor`, 570 lines) is **not** the same layout:

- a `dl` summary of four facts (engine, execution, container TLS trust, resource observation) with its own pills;
- an engine grid of cards with version, runtime, image and digest;
- an image pull action;
- a TLS-trust panel with its own state machine and focus deep link;
- resource providers split into current and other.

It has no list of like-for-like capability rows that `FrontendTestingCapabilitiesPresentation` could feed, so a shared renderer would have been a rewrite rather than reuse. Its baseline still counts raw buttons, local pills and glyph icons. **Follow-up:** move it to `StatusSummary` (headline from the engine/resource counts), use full-width Details for Engines / Container TLS trust / Resource providers, show providers as `CheckRow`s (the new Tags slot fits the metrics, the Actions slot fits «Pull the configured image»), and keep Technical details collapsed. Its tests (`PerformanceTestEnginesDashboardTests`) assert today's markup closely, so it needs its own round.

## Tests

- bUnit `FrontendTestingCapabilitiesPanelTests`:
  - the headline comes from the counts (all available, with problems, not read, loading, refresh keeps the rows);
  - Refresh sits under the counts;
  - problem groups are open and healthy groups closed with a line, and the person's choice is kept;
  - row tones per state;
  - plain and technical name, Used by tags, why;
  - fix links and the Technical details action;
  - the honesty row («Available here · not configured for M2LB DEV»);
  - How to read, Technical details and Developer diagnostic are collapsed, with the developer diagnostic last;
  - Technical details opens in edit mode;
  - no old card markup, only kit rows, no inline styles;
  - the counts agree with the rows.
- bUnit `SystemSettingsFrontendEngineCapabilitiesTests` gains one test: the diagnostic is inside the collapsed Developer diagnostic, last on the card, and it uses a kit Select and Button.
- bUnit `CheckListTests`: Tags, Actions, ActionsBelow.
- Playwright `FrontendCapabilitiesWorkflowTests` (written, **not run**):
  - the headline agrees with the count tags and the row statuses;
  - Refresh sits inside the summary column;
  - groups are full width and open only with a problem;
  - StableRender;
  - name, value and status never overlap (bounding boxes) at 1440 and 390 px;
  - no horizontal scroll;
  - the developer diagnostic is last and closed;
  - screenshots `ftc-*.png`.
- Not run in this round (per the user: «Don't wait for tests»). Only built: BirkNext.Web with `--no-incremental`, plus the test projects.
