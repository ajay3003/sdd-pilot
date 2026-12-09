# Manual / technical tags and Technical Testing stages (2026-12-06)

Built from the audit decisions of 2026-12-06 (the user's idea, with three adjustments the user accepted). Manual Testing's behaviour is unchanged
except where noted (inherited case tags in its figures).

## Decisions implemented

| Decision | Implemented as |
|---|---|
| Technical Testing has Finn og forstå → Planlegg og klargjør → Testplaner, Manual Testing's UI as the template | The same pages in technical mode: `/technical-testing/discover` (ManualTestingDiscover), `/technical-testing/plan` (ManualTestingPlan), `/technical-testing/plans` (TechnicalTestingPlans, the shared plan list). Header, stages, start view and links switch on the address. |
| System Settings → Manual Testing renamed and common | «Test Planning» (key `manual-testing` kept, so old links work); the dashboard tab says «Manual Testing dashboard (Testoversikt)». Every «System Settings → Manual Testing» text now says «Test Planning». |
| A «Manuell og teknisk» plan in both workspaces, with a badge | Unchanged rule (already so since 2026-12-04); badge on the card. |
| Testplaner in Technical Testing shows the tools' results | The per-area results panel (former «Verifiser og undersøk») under the plans. |
| ADO transfer kept for technical plans | Unchanged; the transfer opens in Manual Testing → Testplaner, where the transfer panel lives. |
| Last repair's coverage and readiness kept | Per-area coverage folded above the scenarios in Finn og forstå; readiness checklist folded above the editor in Planlegg og klargjør; both open by themselves when arriving with `?area=` / `?work=`. |
| Protected plans stay Manuell and unchanged | No change to them; the plan-tag suggestion is never shown on a protected plan. |
| Verktøy stays separate | Unchanged. |
| Tags: Manuell / Teknisk / Manuell og teknisk | Scenarios and plans: three values; a case: Manuell or Teknisk (a «Manuell og teknisk» scenario gives two cases). |
| Inheritance only from the structural parent; low risk | See below. |

## Tag inheritance

Precedence for a scenario: **a person's choice on the scenario → a person's tag on its structural parent → the specification's declaration →
the classification rules → … (unchanged)**.

* **Structural parent** (`ScenarioClassification.ParentKeyOf`): Spec Kit → the user story; OpenSpec → the one requirement the scenario is
  written under. A requirement merely *named* in a Spec Kit story or scenario is never a parent (Spec Kit has no structural link between
  user stories and requirements; measured in the M2LB fixtures: PersonService 0 mentions, SkoleService 62, some pointing at other documents).
* **Stored as one user rule** for that specification and parent (`parent:<path>#<key>`), so the classification preview, change log and the
  per-project on/off switch cover it. Removing the tag or switching the rules off restores the earlier classification exactly.
* **Set in Finn og forstå** on the user story card: «Merk hele brukerhistorien: Manuell | Teknisk | Manuell og teknisk | Ikke merket» (2026-12-09: «Fra reglene» renamed; it removes the tag so the rules decide)
  (`ParentTagControl`), same write permission as the rest of Finn og forstå. The scenario's reason says «Arvet fra brukerhistorien US3 (merket … av en person)».
* **Cases** (`TestPlanSuggestionService.WithInheritedKinds`): a case without its own tag inherits its scenario's decision (a person's choice,
  a parent tag or a rule) — Manuell or Teknisk only; computed when the overview is read, never stored. `OverviewCase.EffectiveTestKind` is used
  by Testoversikt's «Manuell/Teknisk» chart and lists, the Release evidence rows and Technical Testing's case figures. The editor shows
  «Arvet fra scenarioet: …» for a case without its own choice when the scenario has a reviewer's decision.
* **Plans**: `TestPlanKinds.SuggestFrom` — the cases' tags suggest a plan tag; the plan card shows «Testtilfellene tilsier «…» · Merk som …»
  when it differs. Never applied by itself.

## Moving between workspaces

Changing a scenario's tag (Finn og forstå), a user story's tag, or a plan's tag («Merk som», or the suggestion) moves it; nothing is copied or
deleted. Plans live in one store.

## Navigation and addresses

* Technical Testing sidebar: Teknisk testoversikt · Finn og forstå · Planlegg og klargjør · Testplaner · Integrasjonstesting (then Verktøy).
* `technical-testing/assess`, `/configure`, `/verify` redirect to discover / plan / plans and keep their query.
* All Modules labels: «Technical discover & understand», «Technical plan & prepare», «Technical test plans» (unique beside Manual Testing's).

## Tests

* Backend (built to a scratch output because the user's own BirkNext on :5000 holds `bin\Debug`): classification, overview, source-driven
  planning, plan-kind, protected/seeded plan tests and the new `TagInheritanceTests` (8) — **186 passed, 0 failed, 52 skipped** (browser-only journeys).
* Frontend: Technical Testing, Manual Testing, System Settings, navigation, documentation, classification, plan list, feature visibility,
  plan-prepare, release evidence, guide and test-plan tests — **1 281 passed, 0 failed** (20 tests updated to the new stages and routes).
* Browser: see the commit message (TechnicalTestingWorkflowTests, NavigationWorkflowTests, IntegrationTestingWorkflowTests, ManualTestingWorkflowTests on a fresh publish).
* Not run: the full backend and frontend suites, the full browser suite.

## Not done / limitations

* **FR coverage rule** (an FR tagged «Manuell og teknisk» needs a manual and a technical case; unlinked FRs say «Ikke koblet») — the agreed
  separate step; not built.
* **OpenSpec parent tag in the UI**: the classification supports it (requirement as parent, tested), but Finn og forstå shows the control on
  user story cards only; OpenSpec requirements have no control yet.
* Testoversikt's own rows (`RowRuleDecisions`) apply technical story/parent rules only, as before (manual parent tags reach the figures through
  the discovery's rule decisions).
* The editor's «Arvet fra scenarioet» uses a reviewer's scenario decision; a parent tag or rule shows as «Forslag» there (the figures use all three).
* Transfer, create, import and structure links from Planlegg og klargjør in technical mode open Manual Testing → Testplaner (where those panels are).
* Manual Testing's plan list in Planlegg og klargjør is unfiltered as before; the technical mode lists Teknisk / Manuell og teknisk plans.
