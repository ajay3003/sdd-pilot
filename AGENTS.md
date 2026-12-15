# BirkNext: rules for AI agents

Codex and other agents read this file; Claude reads CLAUDE.md (same content).

## UI rules (summary of [AIAssisted/docs/ui-rules.md](AIAssisted/docs/ui-rules.md); read it before any UI change)
1. Reuse before build: a page with an action that needs prerequisites renders through the kit **ReadinessPage** (ReviewPage, ExplorerPage, DashboardPage for the other kinds).
2. BirkNext.Ui kit only, icons included; a missing component is created in the kit with a UiGallery card, never raw HTML in a page (a row of tags = BadgeRow, a source filter = SourcePicker; never a page-local pill/badge class).
3. Purpose first, in one line of at most 15 words; no explanatory paragraphs; long text lives in the user guide behind «Slik gjør du».
4. No file names, file:line, code or variable names in visible text: SourceRef, CodeChip, tooltip or a fold-out.
5. Generic titles: project and product names (M2LB, YARP, Terraform …) are evidence badges, never title words.
6. Status never greener than its details: readiness only from the shared ReadinessEngine; one pill + one card per page; disabled reason = RunDisabledReason; a High/Critical finding → pill «Not ready» but the action stays enabled (findings never disable it); «needs review» = «Ready with limits».
7. Cards and badges with the status beside its label; setup above the action, results after; advanced parts folded.
8. Tooltips on every non-obvious control; a disabled control says why; icon-only buttons have AriaLabel.
9. ContextBar for project and test environment, «(filter)» pickers otherwise; QA upper case; never production; no flicker; kit status colours.
10. English on tool pages and System Settings, Norwegian on Manual/Technical Testing, Headless E2E and the guide; new pages get a guide section and Feature Visibility.

**Run the UI guard tests before you commit** (they fail on any new violation; baselines may only shrink):
`dotnet <BirkNext.Web.Tests.dll> -filterVSTest "FullyQualifiedName~UiRulesGuardTests|FullyQualifiedName~UiTemplateSourceScanTests|FullyQualifiedName~ReadinessPageTests"`
Every job brief copies [AIAssisted/docs/ui-rules-checklist.md](AIAssisted/docs/ui-rules-checklist.md) and its report fills it in.
