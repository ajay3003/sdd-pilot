# BirkNext UI rules

The rules every BirkNext page follows. They come from the same review comments, given again and again. BirkNext is for **testers**, not developers.
Guards in `AIAssisted/frontend/BirkNext.Web.Tests/UiTemplate/UiRulesGuardTests.cs` (and `UiTemplateSourceScanTests.cs`) fail the build on a new
violation; today's violations are on a baseline that may only shrink. Every job brief carries `AIAssisted/docs/ui-rules-checklist.md`.

### 0. Reuse before build: four page templates
**Why:** the same thing built twice drifts apart, and status then disagrees between pages.
Every page uses one of the kit's page templates, or the readiness-page inventory lists it as «other» with a reason:
- **ReadinessPage**: a page or tab whose action (Run, Generate, Push, Approve, Import, Export, Check, Transfer) needs prerequisites. Built.
- **ReviewPage**: every review page; it composes ReadinessPage and adds «What was reviewed» (kit Diagram, a node click filters the findings), scope, folded advanced settings, the summary from the same findings as the cards (shared `ReviewFinding`/`ReviewCoverage`; no findings with partial coverage is «Ready with limits»), findings as kit cards by severity then area (duplicates across environments merged, evidence in «Where this comes from»), extras as tabs and the earlier runs. Built; inventory `AIAssisted/docs/review-inventory.md` (model page: Dependency Review).
- **ExplorerPage**: import and browse; one import state on every explorer (nothing imported, importing, imported with «Import again» in ⋯, stale or failed, format not supported), the source badge, navigation (kit Tree) beside the content. Built; inventory `AIAssisted/docs/explorer-inventory.md`.
- **DashboardPage**: overviews and Testoversikt; title row with scope badges, «Updated» and refresh, one purpose line, KPI tiles (number, label of at most 3 words, kit tone, tooltip, click-through), status bars, at most 5 «needs attention» items, sections in a grid, the empty state. Built; inventory `AIAssisted/docs/dashboard-inventory.md`.

Status, prerequisites, summaries, pickers and diagrams also reuse the shared piece: the ReadinessEngine (`AIAssisted/shared`) and the kit ReadinessPill and
ReadinessCard, ContextBar, EnvironmentPicker and SourcePicker, the kit Diagram, and StatusBar. A page never builds its own «prerequisites /
forutsetninger» list, counter banner or «neste steg» box. Inventory: `AIAssisted/docs/readiness-page-inventory.md`. Guards: G6b, G6c (G6d ends the queue).
✅ `<ReadinessPage Title="Headless E2E" Report="@report" …>` ❌ a hand-built «3 av 5 forutsetninger mangler» callout above Run.

### 1. BirkNext.Ui kit only, icons included
**Why:** one look, one behaviour, accessible by default. A missing component is created in the kit (generic, with a UiGallery card), never raw HTML in a page.
✅ `<Button>`, `<Select>`, `<Details>`, `<Table>`, `<Icon Name="…">` ❌ `<button>`, `<select>`, `<details>`, `<table>`, emoji, `settings-*` classes. Guard: G1.

### 2. Purpose first
**Why:** a tester must know in one glance what the page is for. Every page or tab starts with what it is for a tester, in one line.
✅ «API-tester for godkjente flyter, kjørt i pipelinen mot QA.» ❌ a heading followed by three paragraphs of background.

### 3. Text budget
**Why:** long text is not read. The intro is at most 15 words. No explanatory paragraphs under headings. A row or card is a short title (at most 6 words) + a badge +
one action. Explanations go in a tooltip or a fold-out. Descriptions are clamped to 2 lines with «Vis mer» (ClampText). Long explanations live in the user guide,
behind «Slik gjør du».
✅ purpose line + GuideLink ❌ a 60-word paragraph. Guards: G3 (more than 25 words, too many paragraphs), G7 (font smaller than the kit's smallest size).

### 4. No file names or code in visible text
**Why:** testers do not read code. No file names, `file:line`, code identifiers or variable names in visible text. They go in a tooltip, the «Where this comes from»
fold-out, a SourceRef or a CodeChip.
✅ `<SourceRef File="src/OrderHandler.cs" Line="42" />` in a fold-out ❌ «See OrderHandler.cs:42 and appsettings.QA.json». Guard: G4.

### 5. Generic titles
**Why:** the page works for every project. No project names (M2LB) or product and framework names (YARP, Wolverine, Terraform, Azure Service Bus) in titles or headings.
A detected product is an evidence badge (ReadinessPage `Evidence`), and a type that cannot be read is stated as a limit.
✅ «Gateway Review» + a `YARP` badge ❌ «YARP Gateway Review». Guard: G2.

### 6. Status never greener than its details
**Why:** a green summary over red details destroys trust. Every summary, hero and readiness comes from the same data as its details, through the shared readiness engine:
Ready / Ready with limits / Not ready. Every action with prerequisites shows them as engine facts (pill + card), and its disabled reason is `RunDisabledReason`.
✅ ReadinessPage with one report ❌ a hand-coded green «All checks passed» Alert. Guards: G6, G6b.
**Findings and the action (user decision 2026-12-15):** on every ReviewPage the shared pill and card match the findings summary: High/Critical means «Not ready», and Medium/Low means «Ready with limits». The action (Run / Check again) stays enabled with no disabled reason when findings are the only issue. Findings feed the pill's state, never `RunDisabledReason`; only real prerequisites (missing input, sign-in, sources) disable the action, because running again is how a tester checks that a fix worked.
✅ G-WAF High → pill «Not ready», «Run checks» enabled ❌ pill «Ready with limits» over a «Not ready» summary, or Run disabled because of a finding.

### 7. Readiness once per page
**Why:** a repeated banner is noise. The header pill and one card with one line; limits folded. Never a banner repeated on every tab.
✅ the card on the action's tab, the pill on every tab ❌ the same readiness callout at the top of each tab. Guard: G6.

### 8. Cards and badges, not full-width rows
**Why:** the eye pairs a status with the label beside it. The status badge sits next to its label, never spread label | text | far-right pill.
✅ `<CheckRow Label="…" Status="…">` ❌ a flex row with `justify-content: space-between` and the pill at the far end. Guard: G7.
A row of several tags or badges is the kit `<BadgeRow>`; a single label is `<Tag>`, an interactive one `<Chip>`, a count `<Badge>`.
✅ `<BadgeRow><Tag …/><Tag …/></BadgeRow>` ❌ `<span class="xx-badges">` or any page-local pill/chip/badge/tag class. Guard: local-pill (UiTemplateSourceScanTests).

### 9. Setup above the action, results after
**Why:** read top to bottom: choose, check, act, see. Long or advanced parts are folded. ReadinessPage fixes the order: Setup, card, Action, Results, Details, Diagram.
✅ scope picker, then Run, then the findings ❌ a Run button above the options it uses.

### 10. Tooltips
**Why:** a control must explain itself without a manual. Every non-obvious control has a tooltip; a disabled control says why; jargon only in tooltips.
✅ `<Button Disabled="@x" DisabledReason="Velg et miljø først.">` ❌ a grey button with no reason; an icon-only button without AriaLabel. Guard: G5 (scan + kit DEBUG check).

### 11. Shared pickers
**Why:** the project and environment are chosen once, in one place. The ContextBar (header) chooses the project and test environment. A page that filters uses
EnvironmentPicker or SourcePicker, labelled «Environment filter» or «(filter)». QA is written in upper case. Never production.
✅ Gateway's «Environment filter» ❌ a page's own project dropdown, or a «Prod» option.

### 12. Merge duplicates
**Why:** the same finding five times hides the one that differs. Identical findings across environments are one card with environment badges; empty groups are one muted line.
✅ one card «Route has no timeout» with QA · TEST badges ❌ the same card once per environment.

### 13. Dynamic diagrams
**Why:** a picture of the relations beats a list. Where relations exist, the kit Diagram is built from the analysed code, never drawn by hand.

### 14. No flicker
**Why:** jumping content loses the reader. Set the reported state, never flip it on events; kit Details with `@ondetailstoggle`; StableRender in every journey.

### 15. Status bar colours
**Why:** one colour means one thing everywhere. Bestått green, Feilet red, Blokkert orange, Ikke kjørt grey, Uten testtilfelle neutral (kit StatusBar).

### 16. Language split
**Why:** each audience reads its own language. English on tool pages and System Settings; Norwegian on Manual and Technical Testing, Headless E2E and the user guide.
Shared components take a `Language` parameter. Write «testplan / testplaner» and «testflyt / testflyter».

### 17. Every new page or tool
**Why:** a page nobody can find or switch off is unfinished. It gets a user guide section and a Feature Visibility registration. Guard: G8 (FeatureVisibilityInventoryTests, UserGuidePageTests).

### 18. Seeded is editable; moves ask first
**Why:** testers own their plans. Seeded items are editable and deletable; only protected items are read-only. A move between workspaces asks first.

## Guards

| Guard | Rule | Test | Baseline |
|---|---|---|---|
| G1 | 1 | `UiTemplateSourceScanTests` (raw button, input, select, details, table, `settings-*`, glyphs, local pills) | `ui-template-baseline.json` |
| G2 | 5 | `UiRulesGuardTests` `g2-product-title` | `ui-rules-baseline.json` |
| G3 | 3 | `g3-long-text`, `g3-paragraphs`; bUnit word counts (Headless E2E Oversikt) | same |
| G4 | 4 | `g4-file-reference` | same |
| G5 | 10 | `g5-disabled-without-reason`, `g5-icon-only-without-name`; kit `UiLint` in DEBUG | same |
| G6 | 6, 7 | `g6-success-summary`, `g6-repeated-readiness`; `ReadinessEngineTests`, `ReadinessPageTests` | same |
| G6b | 0, 6 | `g6b-own-prerequisites` | same |
| G6c / G6d | 0 | `g6c-readiness-outside-template`; inventory completeness; G6d (skipped) = the baseline is empty | same |
| G7 | 3, 8 | `g7-small-font`, `g7-far-end-status` | same |
| G-EX1 / G-EX2 | 0, 1 | `ExplorerPageTests` (every explorer in `explorer-inventory.md` renders through ExplorerPage; its files hold no old-school UI) | `ui-template-baseline.json` (their entries removed) |
| G-DB1 / G-DB2 / G-DB3 | 0, 1, 6 | `DashboardPageTests` (every dashboard in `dashboard-inventory.md` renders through DashboardPage; its files hold no old-school UI; the tile counts equal the detail data they open) | `ui-template-baseline.json` (their entries removed) |
| G-RV1 / G-RV2 | 0, 6 | `ReviewPageTests` (every review in `review-inventory.md` marked migrated renders through ReviewPage; every review page is listed; the not-migrated queue only shrinks; a summary is never green while coverage is partial) | `NotMigratedCeiling` in the test |
| G8 | 17 | `FeatureVisibilityInventoryTests`, `UserGuidePageTests` | none |

Run before every commit: `dotnet <BirkNext.Web.Tests.dll> -filterVSTest "FullyQualifiedName~UiRulesGuardTests|FullyQualifiedName~UiTemplateSourceScanTests|FullyQualifiedName~ReadinessPageTests"`.
After a fix, record the lower numbers: set `UI_RULES_WRITE_BASELINE=1` (or `UI_TEMPLATE_WRITE_BASELINE=1` for G1), run the tests, and lower the
ceiling in `UiRulesGuardTests.Ceilings`. A new violation is fixed, never added to a baseline.
