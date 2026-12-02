# BirkNext — «Manuell E2E» plan: source-to-plan fidelity audit (2026-12-02)

Labels: **CONFIRMED BUG** · **UX IMPROVEMENT** · **CORRECT EXISTING BEHAVIOR** · **UNVERIFIED** · **PRODUCT DECISION NEEDED**

Archive: M2LB.zip, sha256 `bbc3ec2b1fe08251dd7377f24b9d0933c0052d3cbff8d4b9122a367c1f581eea`. This is the same archive the isolated browser
verification imports, so the counts below are for the same source as the reviewed plan.

## 1. Summary

The reviewed «Manuell ende-til-ende» plan had 30 items, and the review was right not to accept it as manual E2E work. Measured over the real
producers (`E2EPlanFidelityAuditTests`), the 30 items are 19 Skolenærvær test-pack scenarios, 8 test-specification tests (HendelseService 3,
RevisjonService 5) and 3 Skolenærvær guide flows. **BirkNext's own classifier gave 27 of the 30 the subject «Teknisk E2E»**, yet proposed «Begge»
for all 30, and «Begge» counts as manual work. That contradiction is the main defect. It is now fixed: on M2LB «Manuell E2E» is the 3 guide flows,
and the 27 technical chains are «Teknisk E2E». A person's saved method choice still decides.

## 2. Findings

| # | Finding | Class | Status |
|---|---|---|---|
| A | The method proposal made every end-to-end item «Begge» when its owners differed (test-pack journeys) or when a test specification declared it end-to-end. Pack checkpoints («PII absent», «Event metadata correct», «Mapping validation»), health checks and a 100-event volume test therefore became manual E2E work, although the same rules classify them as «Teknisk E2E». | CONFIRMED BUG | Fixed: `e2e-rules/4`. A technical chain (pack journey, test-specification test, existing or developer test) is proposed «Teknisk». A business flow (guide or UI user flow) keeps its proposal. |
| B | A plan of «Begge» cases read «30 tekniske testtilfeller», which contradicts «Manuell E2E». The line counted every case that is technical work, «Begge» included. | CONFIRMED BUG (presentation) | Fixed: the line names the two kinds apart («N tekniske og M både manuelle og tekniske (Begge) testtilfeller»). |
| C | Every pack scenario carries the whole journey's steps (`FromPackJourneys`: `Steps = j.Steps`). A variant («E2E-02 · Child not found in Person») and a checkpoint («PII absent») therefore look like the same complete journey. The pack model has no field that tells a variant from a checkpoint. | CONFIRMED (design gap) | Not changed. After fix A these items are technical work and no longer inflate «Manuell E2E». Logical flows are already counted per journey (`E2EFlows.KeyOf`: 3 journeys, not 19). Giving pack scenarios a role (journey variant vs. checkpoint) and their own steps is a **PRODUCT DECISION NEEDED** (the pack definitions are maintained in BirkNext). |
| D | «Ready for execution» is not claimed. A case is «Klar til kjøring» only with an input method, approved Test Data, a reviewed expected result and an observation method (`TestPlanSuggestionEngine` testability). Drafts created from the plan are not ready. | CORRECT EXISTING BEHAVIOR | — |
| E | HendelseService `EndToEndTests.cs` TEST-E-01 ends with `Assert.True(true)` (the GraphQL part is a placeholder). BirkNext takes the test-specification document's declared level and does not inspect the test code. | CONFIRMED (source gap in M2LB) | After fix A the item is technical work. Detecting placeholder assertions in referenced tests is not implemented (recommendation). |
| F | The archive contains the Skolenærvær frontend (`/skole`, `/skole/rapporter`, `/skole/{ChildId}`, `/skole/{ChildId}/{Month}`) and its specifications `Frontend/specs/008`–`011` (Draft). | CORRECT EXISTING BEHAVIOR | These specifications give 143 manual business items (acceptance scenarios and requirements) in Manual Testing, classified «Manuell» (functional, not E2E). That they are deployed and reachable in a test environment is **UNVERIFIED**. |
| G | The created plan opens as a long, fully expanded tree. | UX IMPROVEMENT | Not changed in this round (recommendation: business journeys first, scenarios and cases expandable). |

## 3. Measured population (M2LB, before → after)

| Producer | Items | Subject | Proposed before | Proposed after |
|---|---|---|---|---|
| Skolenærvær test pack (3 journeys) | 19 | Teknisk E2E | Begge | Teknisk |
| Test specifications (TEST-E-nn) | 8 | Teknisk E2E | Begge | Teknisk |
| Skolenærvær guide | 3 | Forretnings-E2E | Begge | Begge (unchanged) |
| **Manuell E2E** (Manuell + Begge) | | | **30** | **3** |
| **Teknisk E2E** (Teknisk + Begge) | | | 30 | 30 |

The 3 manual E2E flows are «Gyldig rapport» and «Utdanningsendring» (source-confirmed) and «Bufdata-fil» (a candidate without a stated expected
result: it starts as «Må avklares»).

## 4. What did not change

- No stored data was changed or migrated. Existing plans, revisions, cases and execution history are as they were.
- Saved method choices still win over the proposal.
- **Correction (follow-up, same day):** an earlier version of this line said a tester can choose «Manuell» or «Begge» for any technical chain.
  That is wrong for the UI. Finn og forstå offers the method choice only for a scenario in the selected specification's user stories
  (`CanSetKind`); pack, guide and TEST-E items have no story, so no page offers the choice for them. A stored choice is honoured (verified in
  the follow-up report), and these items can still be planned explicitly («Teknisk»/«Begge» in Lag E2E-testplan, or «Scenarioer med testmetode
  Teknisk» in Foreslå testplan). See `birknext-manual-e2e-fidelity-followup-2026-12-02.md`.
- E2E status (Confirmed / Candidate / Not E2E), flow counting, scopes and the plan engine are unchanged. The classification is read-time, so
  Testoversikt, Teknisk testoversikt and «Lag E2E-testplan» follow the new proposal at once.

## 5. Tests

- Backend `E2EPlanFidelityAuditTests` (real M2LB): the population is 3 + 19 + 8; only the guide flows are manual by default; every pack and
  test-specification item is «Teknisk E2E»; all 30 remain technical work. Also writes the measured rows (`BIRKNEXT_E2E_AUDIT_OUT`).
- Backend planning, technical and E2E suites (r48): 979 / 981 passed (1 skipped, an isolated browser journey). The one failure
  (`SuggestedTestPlanTests`, which assumed pack scenarios are manual) was updated to the new rule and passes (r49: 23 / 23). It now also asserts
  that a default suggestion leaves pack scenarios out with a stated reason, never silently.
- Web, updated to the new rule (each still asserts the old behaviour where it holds, for example under an explicit «Begge» choice):
  `TechnicalTestingSeparationTests` (3), `E2EPlanCountConsistencyTests` (1). New: the plan line names technical-only and «Begge» cases apart.
- Full Web suite (r52): **10201 / 10201 passed**.
- Not run: the isolated browser journeys (an earlier run was stopped by Claude Code for low system memory) and the full backend shards.

## 6. Recommendations (not implemented)

1. Pack scenario roles: mark each pack scenario as a journey variant or a checkpoint, give a checkpoint its own observation instead of the
   journey's steps, and show checkpoints under their journey.
2. Test-reference fidelity: flag a referenced automated test whose assertion is a placeholder (for example `Assert.True(true)`).
3. Plan view: open on a compact summary of business journeys, with scenarios and prepared cases expandable.
