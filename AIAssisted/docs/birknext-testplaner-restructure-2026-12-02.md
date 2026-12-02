# BirkNext — Testplaner restructure (2026-12-02)

Principle: one action → one form → one preview → one result.

## Before → after

| Before | After |
|---|---|
| Four buttons in a row («+ Ny testplan», «Foreslå testplan», «Lag E2E-testplan for hele prosjektet», «Overfør testplan»). The E2E panel and the new-plan form could be open together on one long page. | Project with «Bytt prosjekt», active/archived counts, three creation actions with one line each, and the plan list. No form is open by default. |
| «Foreslå testplan» opened Ny testplan's form on a fourth start method. | Each action opens only its own form, named in the address: `?create=new`, `?create=suggested`, `?create=e2e`. The older links `?create=1` and `?create=e2e-technical` still work. |
| Ny testplan held «Fra valgte scenarioer» and «Foreslått testplan» next to the template choice. | Ny testplan has only name, Fra mal / Helt tom, and the template's structure. |
| The suggestion offered «Bare ende-til-ende-flyter», the same as the E2E action. | Foreslå testplan has the sources (presets, or the scenarios chosen in Finn og forstå, which is the default when there are any), priority, structure, the exact preview and the stated 300 limit with its over-limit count. «Ta også med» is folded (it opens by itself when changed). The E2E-only choice is not offered twice. |
| The E2E panel covered the whole project only, with candidates always on. | Lag E2E-testplan has Manuell / Teknisk / Begge with exact counts, scope (whole project by default, or one test pack, guide or module), the candidate option (on by default, as before), the other-active-plan option (off by default, as before) and the limit with its over-limit count. |
| «Overfør testplan» page button. | Removed as a duplicate: every plan has its own «Overfør». The `?transfer=` route is unchanged. |

## State and navigation

- Opening a form always starts it clean: a new draft with a new request id. Nothing from another form is carried over. The project, its source
  version and saved method decisions are not form state.
- Avbryt closes the form and replaces its address, so Back does not reopen it. Back from a form closes it. A reload reopens the same form, clean.
- After a create, the form closes and the one result (with «Åpne i Planlegg og klargjør») is shown above the plan list.

## Preview and create parity

All three forms use the same engine as before: the server's suggestion preview, then `project-drafts` with exactly the preview's included ids,
which the server validates against the same discovery. No engine was duplicated and no backend behaviour changed. The cross-plan policy is
unchanged: a scenario in another active plan is included and marked unless the tester ticks «Utelat …», and a plan never holds a scenario twice.

## Tests

- New bUnit: `ManualTestingTestplanerModesTests` (13), covering the default page, the empty state, only the selected form, form switching and
  state isolation, Avbryt, Back and reload, the result after create, the folded options and limit, E2E scope and candidate parity, and over-limit.
- Updated on purpose: 4 tests (the suggestion now has its own form; «Fra valgte scenarioer» moved; the E2E button text), plus the interaction
  inventory (new controls with behaviour and test coverage).
- Focused Web set (r46): 116 / 116 passed. Full Web suite (r43): 10199 / 10200; the one failure (the inventory census) has since been fixed.
- Browser journey `B26_Testplaner_three_creation_workflows_one_form_each_with_exact_preview_create_parity` is written: it checks that create sends
  exactly the preview's ids, reads the stored plan back, and checks 390 px. **It has not run yet**: the run was stopped by Claude Code for low system
  memory. Screenshots will be in its evidence folder (`tp-*.png`) once it runs.

## Remaining limitations

- Scope is by preset (module, test pack, guide, capability, UI pages). A single specification is not a preset in the engine and is not offered.
- The 300-per-plan limit is unchanged (`TestPlanSuggestionService.MaxCases`). It is now stated with its count; changing it is a product decision.
- Browser verification, the full backend shards and the final regression set are still to run.
