# BirkNext — Developer Test Coverage Review («Utviklertestgjennomgang») (2026-12-02)

**Status legend:** ✅ IMPLEMENTED + VERIFIED · 🟡 PARTIALLY VERIFIED · ⛔ UNSUPPORTED · ⏸ NOT RUN · ❓ DECISION REQUIRED

## 1. Executive summary

BirkNext now turns the developer tests of an imported source version into a **review plan** for manual testers: one review group per test class,
each saying what the developer tests check (facts from templates over recognised evidence), what is unknown, at most two questions, and asking for a
decision with a rationale. Clarifications get an owner and a resolution; a confirmed finding becomes ONE unapproved draft case in an ordinary test
plan. Everything is deterministic, offline and rule-based; imported code is parsed, never executed.

A review plan is **not** an execution plan in disguise: it is stored under its own owner key (`developer-review:{project}`), holds no test cases, and
no ordinary plan list, Testgjennomføring, Testoversikt figure, Manuell E2E count or export reads it.

## 2. Branch and commits

Branch `feature/openspec-isolated-route`. `ab837673` (engine, plans, UI, tests) — pushed to ado and origin on request. Results fixes: §18–20.

## 3. Reuse matrix

| Existing component | Capability | Needed | Decision |
|---|---|---|---|
| `DotNetXunitTestDiscoveryProvider` (Roslyn, Source Analysis) | xUnit tests: identity, project/class, file:line, Theory rows, skip, traits, explicit references, source fingerprint | + how each test verifies | **Extended** (provider v2): `SourceTestDefinition.Verification`; no second parser |
| `SourceTestDefinition.StableIdentity` / `SourceFingerprint` | stable test identity, change detection | DEV-010 reassessment | **Reused** unchanged |
| `SourceTestReference` (Confirmed/StronglySupported/Inferred) | explicit FR/US ids per test | DEV-003/012 | **Reused**; qualified per module by the engine |
| `SpecificationCatalogService` (server catalog per project) | requirement id + spec path | qualify FR ids within a module | **Reused** unchanged |
| `TestPlanDraft` storage (`ContentJson`, revisions, lifecycle, 409 on stale) | plan persistence + history | review plan persistence | **Reused** with a new purpose and owner key — no migration |
| `AddManualCaseAsync` + `TestCaseOrigin` (one case per finding and plan) | case from a specialist-review finding | gap → test | **Extended**: origin kind `developer-test-review` |
| `TechnicalCoveragePresentation` (scenario↔test link assessments) | per-link coverage assessment | — | left unchanged (different unit: a link, not a group) |
| `TestWorkClassifier`, `TestScenarioDiscoveryEngine` | scenario method / E2E | — | **not touched** (Manual E2E classification unchanged) |
| New: `DeveloperTestEvidenceExtractor` | library catalog over syntax | assertion/double/host evidence | **new**, justified: no extractor existed |
| New: `DeveloperTestReviewEngine` (shared, pure) | grouping, rules, facts | review groups | **new** |
| New: review page `/manual-testing/developer-review` | — | review workflow | **new**; entry from Testplaner and Planlegg's menu |

## 4. Source fixture

`M2LB.zip` sha256 `bbc3ec2b1fe08251dd7377f24b9d0933c0052d3cbff8d4b9122a367c1f581eea` (verified, = `testdata/M2LB.zip` and the scratch copy). Recounted
independently: 3,209 entries, 45 `spec.md`, 370 `[Theory]`, 2,694 textual `[Fact` (the earlier audit's 2,693; one textual match is not an
attribute — counts are never hard-coded in tests).

## 5. M2LB test inventory

From BirkNext's own discovery (browser preview, r80): **3,064 test declarations in 13 modules → 568 review groups** (one per test class). Every
declaration has evidence; 12 Frontend files use C# syntax the bundled parser cannot read completely (collection expressions): their tests keep
the evidence that was read and say «noen kontroller kan mangle». The four modules of the acceptance (Frontend, SkoleService, HendelseService,
RevisjonService): **1,381 tests → 214 groups** (Frontend 83 / 708, SkoleService 73 / 509, HendelseService 46 / 130, RevisjonService 12 / 34);
priorities 1 Høy, 54 Middels, 159 Normal, 0 Trenger klassifisering. Rule hits (groups): DEV-004 46, DEV-005 16, DEV-006 13, DEV-007 31, DEV-008 1,
DEV-009 21, DEV-012 214, DEV-013 4, DEV-014 4, DEV-015 1. No group has a confirmed requirement link (DEV-003 0): M2LB tests name requirements in
class summaries and comments, which the discovery records as *mentions* — see §10. Unsupported libraries found: none.

## 6–8. Supported patterns (catalog `DeveloperTestEvidenceRules.Version = 1`)

A library counts only in a test project that references its package (xUnit's `Assert` in every xUnit project). Unknown assertion-/mock-like
packages are reported as **unsupported** (never guessed).

| Rule | Library | Recognises | Kind |
|---|---|---|---|
| A-XUNIT-EQ / -BOOL / -NULL / -THROWS / -COLLECTION / -CONTAINS | xUnit, MSTest | `Assert.Equal/True/Null/Throws/Single/Contains…` | equality, boolean, null, exception, collection, membership |
| A-XUNIT-TRIVIAL / A-SHOULDLY-TRIVIAL | xUnit, Shouldly | `Assert.True(true…)`, `true.ShouldBeTrue()` | **always true** (DEV-008) |
| A-SHOULDLY-* | Shouldly | `ShouldBe…`, `ShouldContain…`, `ShouldBeSubsetOf`, `Should.Throw` | as above |
| A-FLUENT-* | FluentAssertions / AwesomeAssertions | `x.Should().Be/Contain/HaveCount/Throw/HaveStatusCode…` | as above |
| A-NUNIT-THAT | NUnit | `Assert.That` | equality (NUnit discovery itself stays unsupported) |
| A-BUNIT-UI | bUnit | `MarkupMatches`, `WaitForAssertion`, checks on `Find/FindAll/Markup/TextContent` | UI |
| A-HTTP-STATUS / A-HTTP-ACCESS / A-HTTP-ENSURE | any | a check mentioning `StatusCode`/`HttpStatusCode.*`; Forbidden/Unauthorized; `EnsureSuccessStatusCode` | HTTP status (a status comparison is NOT an equality check of the result), access |
| B-STORAGE / B-MESSAGING / B-SQL / B-GRAPHQL | Azure SDK, .NET, SQL, GraphQL | `BlobContainerClient`, `GetBlobsAsync`, `*DbContext`, `ServiceBusClient`, Event Hubs clients (`EventHub…Client`), SQL statements, `/graphql` / `query …` literals — in the test body | boundary evidence |
| A-CUSTOM | — | `Assert*/Verify*/Expect*/Ensure*` helpers not in the catalog | a call, never proof (DEV-009) |
| D-NSUBSTITUTE / D-MOQ / D-FAKEITEASY / D-WIREMOCK / D-MOCKHTTP / D-HANDWRITTEN | NSubstitute, Moq, FakeItEasy, WireMock.Net, MockHttp | `Substitute.For<T>`, `new Mock<T>`, `A.Fake<T>`, `WireMockServer`, `MockHttpMessageHandler`, `new Mock*/Fake*/Stub*` | test double (target type when named) |
| H-WEBAPPFACTORY / H-BUNIT / H-EMULATOR / H-CONTAINER | Mvc.Testing, bUnit, emulators, Testcontainers | `WebApplicationFactory`, `*WebFactory`, `BunitContext` base, `Render<T>`, `*Azurite*`/`*Emulator*`, `*ContainerFixture` | host / emulator / container |

**Scope:** checks are read from the test method's own body; doubles and hosts from the method (*Method*) and from the rest of its class — fields,
constructor parameters, **primary-constructor parameters (read from the original text, since the bundled parser predates them)**, helpers, base
type (*Class* — «per-test applicability unconfirmed»). **Declared end-to-end:** method/class name (`EndToEnd`, `E2E`) or a comment (`TEST-E-nn`,
«end-to-end», «e2e») — a label, never proof.

## 9. Grouping and identity

One group per **outermost test class** in its project and module (nested classes stay with it); module = the archive's top folder («HendelseService»),
a generic top folder (`src`, `tests`) gives the project instead. `GroupId = dtr1-` + sha256(module|project|class)[..16] — stable across imports.
`EvidenceFingerprint` = hash of the members' identities + source fingerprints + rule versions + link states. Display names come from the source
structure only: folders between the test project and the file (generic ones such as `Modules`, `Integration` dropped) + the class in words without
«Tests» — `Modules/Skole/ReceivedReportsPageTests` → «Skole › Received reports page».

## 10. Traceability

A requirement id a test names is resolved **only inside the test's own module** against the server's specification catalog: one specification →
*Confirmed* (DEV-003); several → *Ambiguous* (all listed, none chosen); none → *NotInModule*; a comment/string → *Mentioned*. A bare `FR-001` never
links across modules or specifications. No link → «Tilknytning ikke bekreftet» (DEV-012), never «untested».

## 11. Rule registry (engine `RuleVersion = 1`)

| Rule | Trigger (exact) | Output | Does NOT establish |
|---|---|---|---|
| DEV-002/011 | a test's class | one group per class, tests consolidated | business capability |
| DEV-003 | a Confirmed/StronglySupported reference defined by exactly one spec in the module | note: requirement link | how much of it is covered |
| DEV-004 | a Substitute / Mock / Fake / HTTP stub | Q: «Er integrasjonen mot den faktiske avhengigheten verifisert andre steder?» | that the real one is untested |
| DEV-005 | bUnit component host + a test double | Q: «Er den sammenhengende arbeidsflyten verifisert i et integrert testmiljø?» | — |
| DEV-006 | a test whose recognised checks are only HTTP status (and access) | Q: «Er det nødvendig å kontrollere forretningsresultatet etter API-kallet?» | that no downstream check exists |
| DEV-007 | storage / messaging / GraphQL in the test body | note: boundary evidence | business correctness |
| DEV-008 | an always-true assertion | Q: «Er testens tilsiktede verifikasjon fullstendig implementert?» | a failed test |
| DEV-009 | no recognised check | note: analysis incomplete | a finding |
| DEV-010 | group fingerprint changed vs the reviewed one | «Trenger ny vurdering» (decision kept) | — |
| DEV-012 | no confirmed requirement link | note: «Tilknytning til krav ikke bekreftet» | «untested» |
| DEV-013 | 401/403 checks | Q: «Er relevant tilgangskontroll tilstrekkelig verifisert …?» | roles covered |
| DEV-014 | emulator/container + (boundary check or declared E2E) | Q: «Finnes det verifikasjon av den reelle tjenestegrensen …?» | — |
| DEV-015 | declared end-to-end AND an always-true assertion (narrow, oracle-validated) | Q, priority **Høy** | what is missing (a person decides) |

Priorities: **Høy** = DEV-015; **Middels** = DEV-008/014/004/013; **Normal** otherwise; **Trenger klassifisering** = nothing analysable. Mock use is
never «high» by itself. Questions are ordered (DEV-015, -008, -014, -005, -004, -013, -006); the page shows two, the rest one click away.

## 12. Example generated review groups (real M2LB, verbatim from the engine)

**HendelseService · End to end** — Høy · `M2LB.HendelseService.Integration.EndToEndTests` · 1 test
- *Hva er testet?* 1 utviklertest … Gjenkjente kontroller: HTTP-status (1 test). Tjenesten startes i testen (HendelseWebFactory). Merket som
  ende-til-ende (kommentaren «TEST-E-01: Full Inngrep intake → visible via GraphQL»).
- *Hva er ukjent?* … En ende-til-ende-merkelapp er ikke bevis på at hele flyten kjøres.
- *Hva bør du vurdere?* **DEV-015** «Testen er merket ende-til-ende, men den gjenkjente verifikasjonen er ufullstendig. Er hele flyten verifisert?»
  (EndToEndTests.cs:10) · **DEV-008** `Assert.True(true, "GraphQL e2e requires auth middleware mocking.")` (l. 34) · DEV-006 status only (l. 30).
- Why useful: the developer's own TEST-E-01 promises intake → GraphQL; the source verifies only the intake status. A tester sees that without code.

**Frontend · Skole › Received reports page** — Middels · 12 tests · UI-komponent
- *Testet:* likhet (9 tester), samling/antall (8), innhold (4); skjermbildet testes som komponent i bUnit; simulerte avhengigheter MockAccessRightsCache,
  MockPersonService, MockSchoolReportService.
- *Ukjent:* per-test use of the doubles; requirement; 12 tests in a file read only partly.
- *Vurder:* **DEV-005** integrated workflow? · **DEV-004** real dependencies verified elsewhere?

**RevisjonService · Full cycle** — Middels · 2 tests
- *Testet:* likhet (2), lagring (2), innhold (1); the service started in the test; runs against AzuriteContainerFixture and ServiceBusEmulatorFixture.
- *Vurder:* **DEV-014** «Finnes det verifikasjon av den reelle tjenestegrensen i et egnet miljø?»; note DEV-007 (BlobContainerClient, l. 70 / 89).

**SkoleService · ReportIntake › Report intake idempotency** — Normal · 3 tests
- *Testet:* HTTP-status (3), likhet (3), samling (1), innhold (1), lagring (1: `SELECT COUNT(*) FROM skolenaervaer.message_intake …`, l. 75); the
  service started in the test (SkoleWebApplicationFactory, a primary-constructor fixture).
- No question: the tests check more than the status (DEV-006 correctly not fired). Notes: FR-018 / SC-007 *mentioned* (class summary), not confirmed.

**Frontend · Skole › Report table** — Normal · 8 tests: innhold (7), likhet (2), samling (1); bUnit component; no doubles → no question. A group
with nothing to ask is shown as such (no invented question).

## 13. Workflow and UI

Testplaner: «Gjennomgå utviklertester» below (not inside) «Opprett testplan» — **superseded 2026-12-03, see §26**: the start is now Testplaner's
second tab. Planlegg og klargjør: «Flere handlinger» → «Foreslå utviklertestgjennomgang». The page: create with a preview (declarations, groups, modules with counts, unsupported libraries, «Opprett
gjennomgang»), the list of reviews; a review: status chips (grupper / ikke vurdert / trenger avklaring / mulige dekningshull / vurdert / trenger ny
vurdering), filters (module, status), compact groups — one open at a time: «Hva er testet av utviklerne?», «Hva er ukjent?», «Hva bør du
vurdere?» (≤ 2, «Flere spørsmål»), «Hva vil du gjøre?» (Ingen ytterligere test foreslått · Mulig dekningshull · Trenger avklaring · Foreslå manuell
test · Send til teknisk vurdering · Ikke relevant for manuell vurdering; rationale required), Avklaringer, Oppfølging, «Kildebevis og testene»
(paged, file:line), Historikk.

## 14. Human review and conversion

Decisions are events (reviewer, time, status, rationale, evidence fingerprint, source version, rule version); history kept; stale writes refused
(409). Clarifications: question + owner (+ evidence ref), comments, «Marker som løst» with the answer. Follow-up only after «Mulig dekningshull»,
«Foreslå manuell test» or «Send til teknisk vurdering»: a **new draft case** (Manuell or Teknisk) in an ordinary plan of the same project — title and
purpose written by the reviewer, nothing generated from test names, no expected result, unapproved; origin `developer-test-review|group`; the same
group again in the same plan returns the existing case — or a **link** to an existing case.

## 15. Version handling

The plan keeps the snapshot it was made from and, per decision, the snapshot and evidence fingerprint reviewed. Opening it against a newer import
compares fingerprints: a changed group → «Trenger ny vurdering» (decision kept, shown); an unchanged group is not touched; a removed class says so
(«det betyr ikke at noe er utestet»). New classes in the newer version are not added automatically (a new review picks them up).

## 16–17. Oracle and false positives/negatives

Independent oracle `DeveloperTestReviewM2lbOracleTests` — expectations written from the source files by hand (paths and lines in the test). Known
false negatives (recorded, not guessed away): messaging done inside a helper (`FullCycleTests.PublishAsync`) is not seen in the test body;
hand-written nested fakes (`ReceivedReportsPageTests.ManyChildrenServices`) are not named Mock*/Fake*/Stub*; fixtures whose type name gives no hint
(`SqlServerTestFixture`) are not classified.

**Oracle results (r82): 5 / 5 pass** — HendelseService TEST-E-01 (status l. 30, trivial l. 34, declared E2E, HendelseWebFactory l. 13, DEV-015/008/006,
Høy), RevisjonService FullCycle (ShouldBeSubsetOf l. 96, ShouldBeGreaterThanOrEqualTo l. 98, BlobContainerClient/GetBlobsAsync, both emulators,
DEV-007/014, no messaging — the known miss), Frontend ReceivedReportsPage (BunitContext l. 18, the three Mock* services at class scope,
DEV-004/005, 12 tests in one group), SkoleService idempotency (primary-constructor SkoleWebApplicationFactory, status l. 36, B-SQL l. 75, no DEV-006),
the four modules grouped with unique, stable ids and every test in exactly one group.

**Defects the acceptance found and fixed before the report:** (1) a group whose file the parser read only partly lost ALL its evidence and showed
«Trenger klassifisering» (ReceivedReportsPage) — now a caveat; (2) an engine crash on groups without a test host (tuple default pattern);
(3) unqualified helper calls (`AssertX(…)`, static imports) were not recorded; (4) «NFluent»-style libraries were not reported as unsupported;
(5) the review page's clarification/follow-up fields enabled their buttons only after the field lost focus (found by DTR) — now on input.

## 18–21. Results

_Filled from run r80._

## 22. Unsupported

NUnit/MSTest **discovery** (the catalog reads their assertions only where xUnit discovery found the test), custom attributes derived from `Fact`,
inherited test methods, MemberData rows, data flow through helpers, source excerpts in the UI (file:line only).

## 23. Decisions required

❓ Whether «Send til teknisk vurdering» should also notify Technical Testing (today: a draft technical case in an ordinary plan). ❓ Whether review
plans should be archivable from the page (today: through the plan lifecycle only). ❓ Whether new classes in a newer source version should be
offered for adding to an existing review.

## 24. Changed files

`shared/DeveloperTestReviewContracts.cs`, `shared/DeveloperTestReviewEngine.cs`, `shared/TestEvidenceContracts.cs`, `shared/TestPlanSuggestionContracts.cs`,
`backend/…/TestEvidence/DeveloperTestEvidenceExtractor.cs`, `…/DotNetXunitTestDiscoveryProvider.cs`, `…/TestPlanning/TestPlanSuggestionService.DeveloperReview.cs`,
`…/TestPlanSuggestionService.cs`, `…/Controllers/DeveloperTestReviewController.cs`, `frontend/…/Pages/ManualTestingDeveloperReview.razor`,
`…/Services/DeveloperTestReviewApiService.cs`, `…/Pages/ManualTesting.razor`, `…/Pages/ManualTestingPlan.razor`, `…/Program.cs`, `…/css/manual-testing.css`, tests.

## 25. Plain-language review for manual testers (2026-12-03, `DeveloperTestReviewPlainLanguage.Version = 1`, catalog v2)

Problem: groups were explained in developer terms (class names, NSubstitute, handlers), so a manual tester could not tell what the functionality
was, what the tests check or what to do. The engine now routes every group to a **track** and explains it in plain Norwegian from verified sources
only — the class/folder words, the developers' own XML `<summary>` (quoted, marked as English), requirement titles from the specification catalog
**in the same module**, and the recognised checks/doubles. Nothing is invented: with too little source the text says «Kilden sier lite …».

Track rules (first match wins; the reason is shown): test-support words (helper, fixture, builder …) → **Kun støttebevis** · a component host (bUnit)
→ **Til manuell vurdering** (a screen) · a technical part (handler + auth, client, serializer, options, contract tests …) → **Teknisk vurdering** ·
declared end-to-end through technical interfaces → **Teknisk vurdering** · a requirement id (FR/NFR/US/SC) named by the tests or the description,
with business words or a catalog title → **Til manuell vurdering** · access/privacy/authorization → manual with an id, else **Trenger
klassifisering** · business words without an id → **Trenger klassifisering** · otherwise **Trenger klassifisering**. Every group is kept; the
review opens on the manual queue.

An opened group answers «Hva handler dette om?» (with its source), «Hva vet vi fra utviklertestene?» (plain check words; simulated services,
emulators and trivial assertions said in words; test names folded and marked «et navn er ikke et bevis»), «Hva betyr dette for deg som manuell
tester?» (≤ 2 plain questions mapped from DEV-015/005/013/006/014/004/008), «Hva bør skje videre?», and «Din vurdering» preselects a suggested
status (screen/business rule → Foreslå manuell test unless real storage/messaging is checked without doubles; technical → Send til teknisk
vurdering; support → Ikke relevant; otherwise Trenger avklaring). Class names, recognised facts, unknowns and the rule questions are behind «Vis
kildebevis». The title is «{kind in Norwegian}: {source words} — {module}»; the kind comes from the class name's head noun (its last business word,
e.g. «Report intake idempotency» → Duplikatbehandling), else the folder. The plain-language version is part of the evidence fingerprint.

Oracle (real M2LB): PersonService `ApiKeyAuthHandlerTests` → Teknisk vurdering «Autentisering: Api key auth handler — PersonService»;
Frontend `ReceivedReportsPage` → manual (screen); SkoleService `ReportIntakeIdempotency` → manual «Duplikatbehandling: …» with the developers'
description quoted; HendelseService `EndToEndTests` → technical with «stopper før slutten». No group text names NSubstitute, IOptionsMonitor,
Shouldly or a DEV- rule id. Track counts per module: §25.1.

### 25.1 Tracks on real M2LB (archive `bbc3ec2b…`, run r91, `m2lb-developer-review-tracks.md`)

| Module | Groups | Til manuell vurdering | Teknisk vurdering | Trenger klassifisering | Kun støttebevis |
|---|---|---|---|---|---|
| Frontend | 83 | 55 | 5 | 22 | 1 |
| HendelseService | 46 | 2 | 33 | 10 | 1 |
| PersonService | 48 | 8 | 31 | 9 | 0 |
| SkoleService | 73 | 23 | 18 | 31 | 1 |

A manual tester of PersonService now starts from 8 groups instead of 48; the 31 technical groups (auth handlers, clients, options) go to
technical review, and the 9 the source does not explain are left for classification rather than guessed. Sample (verbatim): «Skjermbilde: General
roles page — Frontend» — 13 tests check content, values, presence and lists; the screen is tested alone with simulated services; questions: «Er
skjermbildet prøvd sammen med de ekte tjenestene og med riktige brukertilganger?»; suggested «Foreslå manuell test».

## 26. Testplaner two tabs (2026-12-03)

Testplaner has two tabs in the Finn og forstå style (`mtw-tabs`/`mtw-tab`): **Testplaner** (default; the project line, «Opprett testplan», the
saved plans, «Testplanene er felles …») and **Utviklertestgjennomgang** («Se hva utviklerne har testet, vurder mulige mangler og registrer behov for
ytterligere testing.»; the new-review preview and the saved reviews). The tab is in the address (`manual-testing/plans?tab=utviklertester`); a
switch is a history entry (Back returns), other query values are kept; the review tab is rendered when first opened (the developer tests are read
then, not on every Testplaner visit) and then kept hidden, so each tab keeps its own choices. The separate «Gjennomgå utviklertester» button is
removed; Planlegg og klargjør's «Foreslå utviklertestgjennomgang» opens the tab; `manual-testing/developer-review` opens one review (`?plan=`), its
back link returns to the tab, and the address without a review is replaced by the tab. No sidebar item, no migration, no engine or plan-rule change.

