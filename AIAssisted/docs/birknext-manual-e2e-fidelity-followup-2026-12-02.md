# BirkNext — Manual E2E fidelity follow-up (2026-12-02)

Labels: **CONFIRMED BUG** · **UX IMPROVEMENT** · **CORRECT EXISTING BEHAVIOR** · **UNVERIFIED** · **PRODUCT DECISION NEEDED**

Follows `birknext-manual-e2e-plan-fidelity-audit-2026-12-02.md` (commits `969635f4`, `d4fec869`, accepted). Archive: M2LB.zip, sha256
`bbc3ec2b1fe08251dd7377f24b9d0933c0052d3cbff8d4b9122a367c1f581eea`. The repository's git-ignored `AIAssisted/testdata/M2LB.zip` is a
different, older archive (`22339207…`) and was not used.

## 1. Independent oracle for the Manual E2E population

The expected identities are read from the raw sources with the test's own parsing, never from the discovery engine or the classifier
(`E2EPlanFidelityAuditTests.Oracle`):

- **Guide business journeys:** a scenario in `skolenaervaer.guide.json` whose own steps run through two or more components. That gives 3 of the
  22 guide scenarios: `gyldig-rapport` (altinn → mm → skole), `utdanningsendring` (birk → skoleadapter → skole), `bufdata-fil`
  (periodelaas → bufdata).
- **Documented E2E tests:** the `**TEST-E-nn**` lines of the archive's test specification documents. That gives 8: HendelseService TEST-E-01..03
  and RevisjonService TEST-E-01..05.
- **Test-pack scenarios:** the Skolenærvær pack definition. That gives 19: Utdanningsdata 1, Rapportmottak 12, Periodeavslutning 6.

Result: **«Manuell E2E» = exactly the 3 guide journeys; «Teknisk E2E» = exactly all 30** (the guide journeys as «Begge»).

«Bufdata-fil» keeps no expected outcome because the guide itself marks it `NeedsClarification`. That is faithful to the source:
**CORRECT EXISTING BEHAVIOR**.

The Skolenærvær frontend specifications (`Frontend/specs/008`–`011`) stay functional UI scenarios («Manuell», not E2E). Screens calling
backend services do not make them E2E. The browser journey asserts that no frontend scenario is in the manual E2E population.

## 2. Confirmed defects and corrections

| # | Finding | Class | Status |
|---|---|---|---|
| 1 | The audit report said a tester can choose «Manuell» or «Begge» for any technical chain. Finn og forstå offers the method choice only for a scenario in the selected specification's user stories (`CanSetKind`). Pack, guide and TEST-E items have no user story, so **no page offers the choice for them**. A choice stored through the API is honoured by every figure and every plan (browser journey MEF step 3). | CONFIRMED (pre-existing UI gap; report corrected) | Not changed. Where to store a choice for a story-less item is a **PRODUCT DECISION NEEDED**. Until then these items are planned explicitly: «Teknisk»/«Begge» in Lag E2E-testplan, or «Scenarioer med testmetode Teknisk» in Foreslå testplan. |
| 2 | For pack scenarios, E2E status follows whether the pack *states* an expected outcome, not whether it can be verified. «PII absent» (`NotAssessed`: "no dataset evidence is available") is «Kildebekreftet», while «E2E-01 · Valid report» (`Supported`, runnable) is «Kandidat» because the pack states no separate outcome for it. | CONFIRMED (semantics) | Not changed (pack semantics are out of scope without approval). The NotAssessed and Passed distinction is preserved: a NotAssessed scenario is still marked and never shown as passed. |
| 3 | The saved-plan tree listed every scenario of every group, expanded («Vis struktur»). | UX IMPROVEMENT | Fixed (section 3). |

## 3. Saved-plan tree (Testplaner → «Vis struktur»)

- **Compact summary:** «N scenarioer i planen · M uten testtilfelle · K testgrupper», with «Vis alle» / «Skjul alle».
- **Collapsed groups:** every group starts collapsed and shows its name, its scenario count («+n i undergrupper») and a «N uten testtilfelle» tag.
- **One group at a time:** a group opens on its own. Its header is a native button (Tab to reach it, Enter or Space to open and close it) with
  `aria-expanded` and `aria-controls`.
- **Order and links:** the plan's suites, their order and every identity are unchanged; this is display only, with no persistence or plan-identity
  change. A group with more than 15 scenarios links to the plan in Planlegg og klargjør.
- **Narrow screens:** the indentation shrinks at 390 px, with no horizontal scroll.

## 4. Skolenærvær pack: proposed roles (audit; nothing changed)

Proposed definitions:

- **Journey (main path):** the complete logical flow, the one a plan takes as its primary E2E case.
- **Variation:** a different business condition or input through the same journey. It may be its own prepared test case, referencing its parent
  journey, with its OWN expected result.
- **Checkpoint:** an assertion about the outcome of a journey or variation. It is listed under its parent as a verification point, never a test case
  of its own.
- **Evidence aid:** a read-only observation tool used while executing (it reads what exists). It is never a test case.

| Journey | Scenario id | Title | Pack support | Expected stated | Status today | Proposed role | Basis (pack text) |
|---|---|---|---|---|---|---|---|
| Utdanningsdata | active-event-scenarios | Active Event scenarios (create, replay, invalid → control) | Supported | no | Kandidat | Journey (delegated; holds its own variations) | "Run from Active Event Testing…" |
| Rapportmottak | valid-report | E2E-01 / MU-01 · Valid report | Supported | no | Kandidat | **Journey** | one valid report through Altinn → MU → MM → report |
| Rapportmottak | person-not-found | E2E-02 · Child not found in Person | Supported | no | Kandidat | Variation | another input: a child Person does not know |
| Rapportmottak | overlapping-report | E2E-08 · Overlapping report | Supported | no | Kandidat | Variation | a second report with an overlapping period |
| Rapportmottak | instance-evidence | Altinn instance evidence (read-only) | Supported | no | Kandidat | Evidence aid | "Reads one existing Altinn instance… Read-only" |
| Rapportmottak | message-verification | Message verification (read-only) | Supported | no | Kandidat | Evidence aid | "Collects the evidence that already exists for one message" |
| Rapportmottak | correction | E2E-07 · Correction | NotAssessed | yes | Kildebekreftet | Variation | a corrected report replaces an earlier one |
| Rapportmottak | multiple-reporters | E2E-09 · Several reporters | NotAssessed | yes | Kildebekreftet | Variation | two reporters, same child and period |
| Rapportmottak | invalid-xsd | Invalid XSD | NotAssessed | yes | Kildebekreftet | Variation (negative) | a schema-invalid report rejected by MM |
| Rapportmottak | period-locked | Period locked | NotAssessed | yes | Kildebekreftet | Variation | a report after the period is locked |
| Rapportmottak | duplicate-report | Duplicate report | NotAssessed | no | Kandidat | Variation | the same report submitted twice |
| Rapportmottak | retrieval-decrypt-failure | Message retrieval/decrypt failure | NotAssessed | no | Kandidat | Variation (technical failure) | MM cannot retrieve or decrypt |
| Rapportmottak | mapping-validation | Mapping validation | NotAssessed | yes | Kildebekreftet | **Checkpoint** | "Mapped values… match the synthetic submission" (of a submitted report) |
| Periodeavslutning | close-valid-period | Close valid period | NotAssessed (operator) | yes | Kildebekreftet | **Journey** | close a period and follow the event to Bufdata |
| Periodeavslutning | event-emitted | Event emitted | NotAssessed | yes | Kildebekreftet | Checkpoint | the event is emitted once for the closed period |
| Periodeavslutning | event-metadata | Event metadata correct | NotAssessed | yes | Kildebekreftet | Checkpoint | the event carries the expected metadata |
| Periodeavslutning | bufdata-receives | Bufdata receives dataset | NotAssessed | yes | Kildebekreftet | Checkpoint | the downstream outcome of the main path |
| Periodeavslutning | pii-absent | PII absent | NotAssessed | yes | Kildebekreftet | Checkpoint | a property of the delivered dataset |
| Periodeavslutning | coverage-metadata | Coverage/row count metadata correct | NotAssessed | yes | Kildebekreftet | Checkpoint | a property of the delivered dataset's metadata |

Summary: 3 journeys, 8 variations, 6 checkpoints, 2 evidence aids (19). If the roles are adopted, a technical E2E plan from the pack would hold
3 journey cases and 8 variation cases, with 6 checkpoints as verification points under their parent and the 2 evidence aids offered as
tools. Scenario identities would stay the same.

**Approval needed** before any change:
1. A `Role` on the pack's scenario descriptor (schema).
2. The generator: checkpoints as verification points, not cases.
3. Whether E2E status for a pack scenario should depend on its support state instead of only on a stated outcome.

## 5. Browser results

(Filled in from run r55 — see section 7.)

## 6. Backend results

(Filled in — see section 7.)

## 7. Results

To be completed from the runs.

## 8. Preserved

Original source evidence. Manual/Technical/Both choices (stored choices honoured; none changed). Existing plans and executions (the first plan's
revision, cases and planned scenarios are unchanged after the later plans and the method choice: MEF step 5). Current E2E grouping
(`E2EFlows.KeyOf`). The NotAssessed and Passed distinction. Critical E2E separation (not touched).

## 9. Remaining approval requirements

1. Method choice for story-less items (pack, guide, TEST-E): where and how a person stores it.
2. Pack roles (section 4): schema, generator and E2E-status semantics.
3. Placeholder source tests (`Assert.True(true)`): deferred, as decided.
