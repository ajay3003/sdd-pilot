# M2LB quality plans, source passage tracking and the update flow (2026-12-06)

Follows on from 9431b2be (requirement coverage rule, OpenSpec tag control, «Arvet» in the editor), which is included in this delivery's
wording fix («merket manuell og teknisk», not «begge»).

## 1. Four protected M2LB plans

The plans are embedded definitions in `backend/BirkNext.Api/Services/TestPlanning/PermanentPlans/`. They are protected like *M2LB – Admin* and
found by the same six source markers.

| Plan | Tag | Cases | Groups | Sources |
|---|---|---|---|---|
| `m2lb-ytelsestest` – M2LB – Ytelsestest | Teknisk | 12 (YT-01..12) | Meldingsinntak · API svartid · UI · adaptere | SC criteria in SkoleService, MU, PersonService, TjenesteService, read-API, Frontend, HendelseAdapter, PersonAdapter; HendelseService «Success Criteria» section (a table without SC ids) |
| `m2lb-sikkerhetstest` – M2LB – Sikkerhetstest | Teknisk | 17 (SI-01..17) | API 401/403 · kode 6/7 · meldingsinntak + hemmeligheter · DPIA | SC/FR plus DPIA DP-06, DP-07, DP-19, DP-22 |
| `m2lb-personverntest` – M2LB – Personverntest | Teknisk | 18 (PV-01..18) | Logger og svar · sletting/oppbevaring · revisjon/leselogg · DPIA | SC/FR plus DPIA DP-05, -09, -12, -16, -18, -20, -21, -23, -24, -26 |
| `m2lb-universell-utforming` – M2LB – Universell utforming (WCAG 2.1 AA) | Manuell og teknisk | 10 (UU-01..10) | Automatiserte revisjoner · tastatur/skjermleser/kontrast · skolesidene | Frontend 001/002/003/005/008/009 SC and FR |

- **Performance cases** carry `testType: Performance` and complete performance fields: subtype, operation, workload, concurrency or arrival
  rate, acceptance criteria, **threshold source**, environment, measurements, monitoring and responsible role.
- **Security cases** carry `testType: Security`.
- **Case tags:** cases are tagged Teknisk by default. Manual checks, such as screen readers and the DPIA review steps, are tagged Manuell.
- **DPIA split:** documentation-only findings (DP-01, -03, -04, -13, -14, -15) are left out.
- **Source check:** the generator checked every criterion, requirement and section against the extracted M2LB archive (sha 98c4c23c…) before it
  wrote the files. No id was missing or struck through.
- **Definition format:**
  - `PermanentTestCase` gains `testKind`, `executionMethod`, `testType` and `performance`.
  - `PermanentSourceRef` gains `criterion` and `section`.
  - `Validate` requires each source to name its document and exactly one of: story+ac, requirement, criterion, section.

## 2. Gaps fixed: what is compared when the source changes

| Before | Now |
|---|---|
| Success criteria (SC-…) were not read at all | Read at import from every `spec.md` (with continuation lines; struck-through and fenced lines skipped) |
| Requirement *text* was never compared (manual links stored `RequirementTextSha256` but nothing compared it) | A manual requirement link is compared with the catalog's current text on every read |
| Performance thresholds were not compared | A performance case follows the SC/FR ids named in `ThresholdSource` / `AcceptanceCriteria`, in **every** plan, from its first save |
| Seeded/protected plans followed scenario links only | They also follow their definition's criteria and document sections (DPIA) |

How it works:

- **At import:** `SourcePassageReader.Capture` reads the success criteria of every spec, plus the sections (headings at levels 2–4, identified by
  a `DP-19`-style prefix or by the heading text) of the documents a definition names.
- **Storage:** `SourcePassageStore` (`App_Data/…/passages/{project}.json`) keeps only the passages, each with a fingerprint over its full text and
  its text capped at 1,500 characters.
- **Per case:** each case stores `DocumentLinks` (`CaseDocumentLink`: kind, path, id, origin, baseline fingerprint and text).
- **On write:** baselines are stamped (`StampBaselines`).
- **On every read:** the current state is filled in (`WithDocumentChecksAsync`).
- **What a change does:**
  - The editor lists the passages with their state.
  - Approval is refused with 409 `source-link-review`.
  - Testoversikt shows the case as *Endret i kilden*.
- **Imports made before this change:** their passages show *Ikke sammenlignet — importer kildene på nytt*, never *Endret*.

## 3. The update flow (common to all plans)

The flow is **Oppdaget → Forslag → Bestem → Ny grunnlinje**. It is the shared component `SourceUpdateFlow.razor`, styled like the step list in
Connected systems / Endpoint Discovery.

- **Shown only while a change is pending.** Otherwise it renders nothing.
- **Detect:**
  - changed or uncertain scenarios;
  - changed or removed requirements, criteria and sections;
  - for seeded and protected plans, a **newer definition** of the case. BirkNext stores `DefinitionFingerprint` per case. An existing plan is
    aligned silently the first time, so there are no false alarms. A changed definition becomes `DefinitionUpdate`.
- **Propose:** `SourceChangeProposals.Review` in `shared/` is the same code in the browser and on the server.
  - Numbers in a changed passage are paired by position, and only when the passage keeps the same count of numbers.
  - The case's matching numbers are replaced field by field: title, purpose, preconditions, steps, expected results, and the performance
    acceptance criteria, workload, concurrency, rate and volume.
  - Ids (`SC-010`) and labels (`p95`) are never treated as numbers.
  - When two changed passages move the same number to different values, that number is left to the person.
  - For a definition update, the proposal is the new definition text.
- **Decide:** `ConfirmSourceLinkRequest(Ref = "*", ApplyProposal)`.
  - **Bruk forslaget** applies the proposal and confirms. **Behold teksten** only confirms.
  - Either way, every changed scenario or passage the source still has gets its new baseline, and the definition is recorded as aligned.
  - A removed passage stays flagged.
- **Nothing is applied automatically.** Approval is blocked while a definition update is pending, as it is for source changes.

## 4. Tests (written; run after the push, one type at a time; see the delivery note)

- **Backend:** `SourcePassageTrackingTests` (11 tests) covers:
  - the criteria and section reader, and capture;
  - stamping and detecting a changed criterion;
  - gone and not-compared passages;
  - proposal and apply;
  - number pairing;
  - no flow without a change;
  - definition alignment and proposal;
  - `Validate` source kinds;
  - the four definitions, including the DPIA split.
- **Backend, updated test:** `The_Renovate_plan_definitions_are_seeded_not_protected_and_valid` now expects the four new protected keys.
- **Earlier backend tests:** `TagInheritanceTests` gains two tests (from 9431b2be).
- **Web:** `SourceUpdateFlowTests` (3 bUnit tests) checks that nothing renders without a change, the four steps with a proposal and the decide
  callback, and that deciding is disabled while dirty or read-only. `RequirementTagCoverageTests` (5 tests).

## 5. Not done yet (queued)

- **DPIA explorer.** It will use the Constitution explorer as a template, with a combo box listing every DPIA or risk file in the import
  (`docs/analysis/dpia-kilder/*.json`, DPIA review .md, ROS/risk .md). It will show:
  - a risk heat map before and after;
  - risks grouped by area;
  - open questions;
  - findings as cards linked to the Sikkerhet and Personvern cases.
- **Risk engine.** DPIA measures checked against evidence in the source (Verified / Partial / Not found / Contradicts), with residual risk
  recalculated.
- **Requirements of generated cases.** Their titles are only ids (`TestScenarioDiscoveryEngine`), so their text is followed only through manual
  requirement links and stored baselines.
- **Translations.** A proposal changes the original text. A Norwegian translation is marked out of date by the existing translation binding, not
  rewritten.
