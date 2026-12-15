# UI rules checklist (copy into every job brief; the job's report fills it in)

Rules: `AIAssisted/docs/ui-rules.md`. Tick each box, or write why it does not apply.

- [ ] **Template (rule 0):** the page uses ReadinessPage, ReviewPage, ExplorerPage or DashboardPage (or is «other» in `readiness-page-inventory.md`); shared pieces reused (engine, ContextBar, pickers, Diagram, StatusBar).
- [ ] **Kit only (rule 1):** no raw `<button>`, `<input>`, `<select>`, `<details>`, `<table>`, emoji or `settings-*`; a missing component was added to BirkNext.Ui with a UiGallery card.
- [ ] **Purpose and text budget (rules 2, 3):** one purpose line of at most 15 words; no explanatory paragraphs; rows are title + badge + one action; long text in the guide.
- [ ] **No file names or code in visible text (rule 4):** SourceRef, CodeChip, tooltip or «Where this comes from».
- [ ] **Generic titles (rule 5):** products and the project are evidence badges, not title words.
- [ ] **Readiness (rules 6, 7):** prerequisites are engine facts; one pill + one card; never greener than the details; disabled reason = `RunDisabledReason`.
- [ ] **Cards and badges (rule 8):** the status sits beside its label.
- [ ] **Order (rule 9):** setup above the action, results after; advanced parts folded.
- [ ] **Tooltips (rule 10):** every non-obvious control; every disabled control says why; icon-only buttons have AriaLabel.
- [ ] **Pickers and duplicates (rules 11, 12):** ContextBar for project/environment, «(filter)» pickers, QA upper case, never production; duplicates merged.
- [ ] **No flicker, colours, language (rules 14, 15, 16):** reported state; kit StatusBar colours; English/Norwegian split, «testplan», «testflyt».
- [ ] **New page (rules 17, 18):** user guide section + Feature Visibility; seeded is editable; moves ask first.
- [ ] **Guards green + baseline not grown:** `UiRulesGuardTests`, `UiTemplateSourceScanTests`, `ReadinessPageTests` pass; `ui-rules-baseline.json` and `ui-template-baseline.json` only went down (numbers in the report).
