# DPIA Explorer and risk engine (2026-12-06)

Follows on from 398e6ba0 / c42d240e (M2LB quality plans, source passage tracking, update flow) and 9a1ca168 (browser tests choose «Alle moduler»).

## 1. DPIA Explorer (`/dpia-explorer`, Document Review)

The explorer is built on the Constitution Explorer's layout. Its UI is in English; the DPIA content stays Norwegian, as written.

- **One box with every document of the latest import**, grouped by kind:
  - **DPIAs**: the source JSON of a DPIA. Every `.json` in a folder whose name contains `dpia` (the bufdir-dpia skill writes `dpia-kilder/del1.json`, `del2.json`, `vedlegg1.json`) makes one document.
  - **DPIA reviews**: Markdown with findings (`## DP-05: …`) and an overview table (ID | Finding | Severity | Status | Action).
  - **ROS and risk analyses**: Markdown whose file name has `dpia`, `ros`, `risiko`, `risk` or `pvk` as a word, with an ID / S / K table.
  - Not counted: skill templates (`.claude/`), `node_modules/`, `bin/`, `obj/`, and names such as `cross-module-pairs.md`.
- **Read once, at import.** `ProjectImportService.CommitAsync` reads the archive while it is in memory and keeps the documents in App_Data (`dpia/{project}.json`). An import made before this change reads «Import the sources again».
- **Tabs:**
  - *Overview*:
    - meta and KPIs (risks; high, moderate and low before → after; findings; findings verified by testplans; open questions);
    - two 5×5 risk matrices, before and after the measures. A cell filters the Risks tab;
    - residual risk; risks by area; summary.
  - *Risks*: search, level chips, a before/after basis, and cards with all fields.
  - *Findings*:
    - severity, status and action from the overview table;
    - **Verified by** lists the testplan cases whose section source is that finding *in the same document* (DP-19 → SI-16 Sikkerhetstest). A finding id alone is not evidence.
  - *Open questions*, grouped by part, with references split out.
  - *Document*: each section as a collapsible panel; `[AVKLARES …]` is marked.
- **Endpoints:**
  - `GET api/test-plan-suggestions/dpia?projectKey=` returns `DpiaSourceList(Captured, CapturedAt, Documents)`;
  - `GET …/dpia/document?projectKey=&id=` returns the document with `Cases`. An unknown id gives 404 `dpia-not-found`.
- **Real M2LB:** 1 DPIA (Del 1 + Del 2 + Vedlegg 1: 15 risks PV-01..15) and 1 review (27 findings DP-01..27). The 5 `.claude/skills/bufdir-dpia` reference files are not counted.

## 2. Risk engine: measures against the source

Every risk's existing measures (sentences) and new measures (numbered items, with «Tiltakseier») are checked against the source of the same import.

| Status | Meaning |
|---|---|
| **Verified** | The controls the measure names are in production code **and** in tests |
| **Partial** | Found in production code or in tests, not both |
| **Not found** | In neither |
| **Contradicts** | Deployable source does the opposite |
| **Not checkable** | A decision, description or routine (Avklare, Vurdere, Beskrive, Bekrefte, Personvernombudet …), an `[AVKLARES …]` point, or names no technical control |

- **Controls:** screening (kode 6/7), access control, no identity numbers in logs, tests that look for identity numbers, encryption/key vault, no keys or passwords in source, passwordless sign-in, deletion/retention, audit trail, schema/version validation, checksums/immutability, pseudonyms. Each control is named in the measure's own words, in Norwegian or English.
- **File classes:**
  - *Production*: everything else, including `appsettings.json` and `appsettings.Qa.json`.
  - *Test*: a folder or name containing `test`, plus `fixtures` and `testdata`.
  - *Local*: `appsettings.Local/Development`, `docker-compose`, `local.settings.json`, `launchSettings.json`, `tools/`, `scripts/`, `*.ps1`, `*.sh`. Local files are neither evidence for a measure nor against it.
  - Documents, specifications and the DPIA folder are not source.
- **Evidence-adjusted residual probability** (`DpiaRiskLevels.Adjusted`):
  - Verified: the documented after-score;
  - Partial: halfway between after and before;
  - Not found or Contradicts: the before-score;
  - Not checkable: the documented after-score is kept.
  - A contradicted *existing* measure removes the credited reduction.
  - Consequence is kept as documented.
  - The result never goes below the documented after-score or above the before-score.
- **Secrets:** a key, password or token value is never kept. The evidence line shows the name and «(value hidden)».
- **In the explorer:**
  - a third matrix, *Evidence-adjusted · from source*;
  - KPIs with a third figure, and «Reductions supported by source: n of m»;
  - an *Evidence-adjusted* basis on the Risks tab;
  - per risk, a badge and adjusted score, and *Measures checked against the source*: each checkable measure with its controls and `path:line` evidence (Against / Code / Tests), plus a count of the measures the source cannot show.

### Real M2LB result

- **PV-11 is Contradicts.** The DPIA says «Ingen passord brukes» and asks for «nøklene som ligger i kildekoden» to be replaced. The deployable `appsettings.json` and `appsettings.Qa.json` of PersonService and PersonAdapter hold an `ApiKey` value. Local and emulator files (`appsettings.Local.json`, `docker-compose.yml`) are not counted.
- **Screening (PV-01) is Verified.** It is in SkoleService code and in tests.

## 3. Tests

Run one type at a time.

- **Backend:** `DpiaSourceReaderTests`, `DpiaRiskEngineTests`, `SourcePassageTrackingTests`, `SourceDrivenPlanningTests` and `ProjectImportService*`: **156 passed, 1 skipped, 0 failed**. Both real-M2LB archive tests ran and passed.
- **Web, full suite** (before the feature flag): 10,389 passed, 6 failed.
  - 5 failures came from the new nav row. It now has its own `DpiaExplorer` feature switch and a home in Architecture → Governance & environments, and the tests list it.
  - 1 was `TestOverviewInteractionInventoryTests` (`mto-choose-module`, from d970608a, not this delivery).
  - The rerun after the fix is reported separately.
- **Browser, full isolated suite** (after 9a1ca168, before these test updates): 32 passed, 27 failed, 16 skipped.
  - **Stale expectations, updated here:**
    - «Godkjente»/«Klar til testing» are figures inside «Testtilfeller» since 80678894 (14 failures);
    - «Manglende testdekning» shows one line while no scenario has a case (5);
    - the Technical Testing sidebar has the «Verktøy» group since 6f09842b (1);
    - Testplaner has four creation actions, including Importer (1);
    - Finn og forstå waits now choose «Alle moduler» in LARGE_5000 and B28 (2).
  - **Open, not caused by this delivery:**
    - `TECH_B` (IncludedByChoice 0, expected 1);
    - `TECH_B13_B68` (TECH-B16 deviation drill 2≠6);
    - `XWS` (Pell's target environment page shows Orla);
    - `CASE_02` (no `mtp-overview-selection` banner within 180 s).
  - The browser suite has not been rerun after the updates.
