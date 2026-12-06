# Test Data page: audit and redesign recommendation (2026-12-06)

Scope: `/test-data` (`frontend/BirkNext.Web/Pages/TestDataPage.razor`, 929 lines, plus `TestDataPage.razor.css`), the components it hosts
(`TestDataTesterReadiness`, `SessionTestIdentitiesPanel`, `XmlFixturePanel`, `TestDataResourceEditor`, `TestDataAssetDialog`,
`TestDataCandidatesPanel`, `TestDataResetPanel`), `TestDataPresentation.cs`, `TestDataApiService.cs`, the backend under
`backend/BirkNext.Api/Services/TestData` including the built-in seeds from commit eff82fe3 (`AuthoredTestDataSeeds.cs`, `Seeds/kode67.json`),
the User Guide topic (`Components/Guide/GuideSetup.razor` `#test-data`) and `DocumentationCatalog.cs`. No code was changed. Paths below are
relative to `AIAssisted/`.

Audience: testers, not developers. Bar: fool-proof, plain empty states, no developer noise, one clear next step.

## Summary

The page is technically thorough and has good bones: a real error state with Retry, labelled filters, a table caption, focus return after dialogs,
and sensitive values that never reach the browser. For a tester, though, it is organised around BirkNext's internal model, not around their
work. The default tab is about Altinn/Skolenærvær (reporter, child, XML fixture, "eight parts" of readiness), so a Kode 6/7 tester who follows
"Endre testbarn og saksbehandlere" lands on a view that says nothing about their data. The data they come to change (the eight seeded
`kode67-*` resources) is on the second tab. It is not marked as built-in, it shows as *Draft*, and it sits behind ten filter controls, eight
columns and a detail row of about twenty facts, among them version hashes and snapshot ids. The «Restore built-in defaults» notice blames
*Reset everything* even when the tester deleted one row themselves. It also does not appear until the page is reloaded.

Recommendation: replace the four tabs with a **data-first library**. The default view is "Data", with built-in sets grouped and labelled, Approve
in the row, technical facts collapsed, and Restore per set. Altinn readiness, session identities and XML fixtures move into one "Altinn & XML" tab.
Requests get their own tab, with a count and only when there is something to do. Sources, data sets, reset and technical documentation move into a
"Maintenance" tab. That tab also holds a permanent Restore built-in defaults.

## UI language check

- The page is **English** throughout: headings, buttons, notices and statuses (`TestDataPage.razor:8-561`). Test Data is a specialist
  module, so this **matches the rule**: System Settings, explorers and specialist modules are English. Manual/Technical Testing, Skolenærvær and
  Kode 6/7 are Norwegian.
- The seeded content is Norwegian (`Seeds/kode67.json:3,7,274,358…`: "Kode 6/7 – syntetiske barn", descriptions). That is data, not UI, and it
  belongs to Norwegian test plans, so it is acceptable. It will appear verbatim in the English table, and that is fine.
- One mismatch crosses the boundary. The Kode 6/7 page tells testers to «Gjenopprett standarddata i Test Data»
  (`frontend/BirkNext.Web/Services/Kode67QuickRun.cs:64,70`), but no control has that name. The button is **Restore built-in defaults**
  (`TestDataPage.razor:25`), and it only exists while something is missing. Norwegian text should name the English control:
  «… i Test Data → *Restore built-in defaults*».

## Findings, ranked by tester impact

Each finding carries a severity: **H** means a tester can get lost or do the wrong thing, **M** means friction or confusion, **L** means polish.
**[S]** marks a small fix that is safe without design approval (see the list at the end).

### H1. The default tab is about Altinn/XML, not about the tester's data
- The default section is `overview` (`TestDataPage.razor:593-594`). It shows `TestDataTesterReadiness` with Reporter, Child, XML fixture,
  Fixture validation and "Readiness in eight parts" (`TestDataPage.razor:110-112`; `Components/TestDataTesterReadiness.razor:24-77`). Below that
  is "Session test identities", which is Altinn reporter/child only (`TestDataPage.razor:154-161`;
  `Components/SessionTestIdentitiesPanel.razor:22-25`, source `altinn-local`).
- The "Next step" logic only knows Altinn roles and the XML fixture first (`TestDataPage.razor:609-616`). A tester who came for Kode 6/7, a
  GraphQL variable or a REST template gets "Choose an approved reporter" or "Generate missing XML fixture".
- With no test pack in the environment, the readiness block says "No test pack declares Test Data roles for this environment."
  (`TestDataTesterReadiness.razor:19`). That is developer vocabulary, and it gives no next step.
- Heading stack on this one card: h2 "Test Data readiness" → h3 "Ready for testing?" → h4 "Readiness in eight parts", plus a row also labelled
  "Test Data readiness" (`TestDataPage.razor:111-112`; `TestDataTesterReadiness.razor:12,48-50,56`). The same idea is said four times.

### H2. Seeded (built-in) data is invisible as such, shows as Draft and loses its origin after an edit
- Seeds are plain authored resources (`backend/BirkNext.Api/Services/TestData/AuthoredTestDataSeeds.cs:104-109`). They are created
  **Unapproved** (`AuthoredTestDataProvider.cs:41`), so all eight `kode67-*` rows show *Draft*, and the Overview counts them under Draft
  (`TestDataPage.razor:118`).
- The only trace of "built-in" is a provenance fact, "Change note: Seeded by BirkNext (editable)" (`AuthoredTestDataSeeds.cs:20,107`;
  `AuthoredTestDataProvider.cs:45`). It sits deep in the detail row (`TestDataPage.razor:444-453`). After the tester's first edit, the current
  version's change note is their own, so even that trace disappears.
- No row badge, grouping or filter says "Built-in · Kode 6/7". The seed set's label (`Seeds/kode67.json:3`, "Kode 6/7 (M01 – Gradert
  tilgang)") never reaches the UI. Testers cannot tell what came with BirkNext, what is safe to edit, and what Restore would bring back.
- The rule "everything seeded stays editable/deletable" **is honoured**. Authored rows get Edit, Duplicate and Delete
  (`TestDataPage.razor:353-365`), and the backend keeps edits (`AuthoredTestDataSeeds.cs:89-101`, "An existing (edited) one is kept"). The rule
  "add-missing only" **is honoured** as well (`AuthoredTestDataSeeds.cs:61-77`, state file `seeded-defaults.json`).
- The delete dialog never says "this is built-in, you can restore it later". The tester has no reassurance before deleting.

### H3. «Restore built-in defaults»: wrong reason, stale visibility, all-or-nothing
- The notice always says "removed by **Reset everything**" (`TestDataPage.razor:24`). For seeds, the flag means "any seed alias is missing"
  (`TestDataResourceService.cs:135`; `AuthoredTestDataSeeds.cs:80-87`). So it also appears after the tester deleted one row, and after
  *Reset Test Data only*, which removes authored resources through `ClearLocal` (`TestDataResourceService.cs:144`). The text is false in both
  cases. The backend comment repeats the stale wording (`TestDataLifecycleService.cs:366`).
- `_builtInsRemoved` is read once, in `OnInitializedAsync` (`TestDataPage.razor:654`). `ReloadAsync` (`TestDataPage.razor:697-704`) does not
  refresh it. If you delete a seed, the notice does not appear until a full reload. Restore a seed by other means and the notice stays. **[S]**
- Restore is only reachable while something is missing (`TestDataPage.razor:20`), and it restores every missing seed at once
  (`AuthoredTestDataSeeds.cs:90-101`). A tester cannot restore just the Kode 6/7 case handlers, and cannot see in advance which items would come
  back.
- The success text lists raw aliases: "Restored: kode67-barn, kode67-saksbehandlere…" (`TestDataPage.razor:677`).
- The *Reset Test Data only* panel says "Protected defaults … are preserved" (`Components/TestDataResetPanel.razor:10-12`). It does not say
  that the seeded Kode 6/7 data **is removed** and must be restored afterwards.

### H4. Entry from Kode 6/7 lands on the wrong tab
- "Endre testbarn og saksbehandlere" links to plain `test-data` (`Pages/SecurityClassificationReview.razor:71`), which is the Altinn Overview.
  The page already supports `?asset=` (it pre-fills search and opens the Assets tab: `TestDataPage.razor:569,594,652`). The link should be
  `test-data?section=assets&asset=kode67-` or, after the redesign, the set's anchor. **[S]**

### H5. The safety line contradicts what the page now holds
- "BirkNext never generates identities or business data." (`TestDataPage.razor:18`, repeated in `GuideSetup.razor:114`.) BirkNext now ships
  synthetic children and case handlers (`Seeds/kode67.json`), and Add data offers "generators" (`TestDataPage.razor:268`). Testers will either
  distrust the line or distrust the seeds. Reword it to: "BirkNext never uses real people. Built-in data is synthetic; sensitive values stay in
  the backend." **[S]**

### M1. Too many controls before the data
- The Assets tab shows the Add bar, a search box and **nine** selects (Data type, Role, Applies to, Status, Scope, Source, Contract, Usage,
  Consumer), all visible at once (`TestDataPage.razor:302-314`, labels `min-width: 9rem`, `TestDataPage.razor.css:20`). With eight seeded rows
  the filters take more room than the table.
- The table has **eight columns** (`TestDataPage.razor:328`) and up to four row buttons: Details, Edit, Duplicate, Delete
  (`TestDataPage.razor:349-370`).
- **Approve is hidden in Details** (`TestDataPage.razor:410-414`). Edit, Duplicate and Delete sit in the row, but the one action a Draft needs
  does not.
- The detail row lists about twenty facts in two `dl` grids plus Structure, Used by, Provenance and Capabilities
  (`TestDataPage.razor:375-470`). These include a 12-character version hash (`:383`), "Intent" (`:394`), "Contract / schema" refs (`:396`),
  Source Analysis snapshot ids and XSD fingerprints (`:451`), and capability tags (`:459-462`). A paragraph on approval semantics follows
  (`:408`). That is developer noise in the tester's main view.

### M2. Intro text says the same thing three times
- PageHeader description (`TestDataPage.razor:15`), the `td-lead` paragraph (`:17`) and the safety note (`:18`) all explain "reusable assets,
  consumers reference, values never shown". `td-lead` is pulled up with a negative margin (`TestDataPage.razor.css:2`, `margin: -1.1rem`) to fake
  one block. **[S]** Keep the header description plus one safety line.

### M3. Empty state of Assets: developer wording, two buttons to the same place, no "Add data"
- The text reads "register a reviewed source candidate, configure the catalog, approve a local reference or register a Schema Studio fixture"
  (`TestDataPage.razor:284`).
- The buttons are "Configure catalog" and "Register approved local reference", and **both link to the same User Guide anchor**
  (`TestDataPage.razor:288-289`, `P.UserGuideHref` = `user-guide#test-data`, `TestDataPresentation.cs:32`). The primary button sends the tester
  to a *collapsed* candidates disclosure on another tab (`:287` → `:488`).
- The obvious action, **Add data** (`:267`), is not mentioned in the empty state. With built-ins restored, the empty state is rare, but after
  *Reset everything* it is the first thing a tester sees. **[S]** The wording and duplicate-button parts are safe to change now.

### M4. "Requests & configuration" is a junk drawer
- One tab holds Requested Test Data (`TestDataPage.razor:191-260`), Candidates from source evidence (`:485-492`), Sources & configuration with
  data sets and a "How Test Data works" paragraph (`:495-540`), Advanced reset (`:543-548`) and Technical documentation (`:551-560`). The tab is
  styled "advanced" and pushed to the right (`:35`, `TestDataPage.razor.css:121`). Yet it is also where a deep-linked consumer request lands
  (`:594`), which is a primary task.
- The User Guide is linked three times in this tab (`:538`, `:553`, and the empty state on Assets).

### M5. Inconsistent verbs for the same act (binding)
- The same act has four labels: "Use for this requirement" (`TestDataPage.razor:79`), "Bind to this requirement" (`:246`), "Add to requested
  Test Data" (`:87`) and "Confirm it fits" (`:75`, `:250`). Two "Edit" buttons behave differently: the authored-data editor (`:355`) versus the
  lifecycle dialog (`:360`). The difference cannot be seen from the row. **[S]** for the label wording only.

### M6. Action feedback is far from the action
- `_actionStatus` renders at the top of the content area (`TestDataPage.razor:104`). Approve and Deprecate live in an expanded detail row far
  below (`:410-418`), so a sighted tester sees no change near the button. `role="status"` helps screen readers only.

### M7. Overlap with other pages
- **Kode 6/7 page**: it reads `kode67-barn`/`kode67-saksbehandlere` directly (`SecurityClassificationReview.razor:1161-1162`) and approves them
  with «Godkjenn og kjør» (`:66,1169`). Approval therefore happens in two places, and Test Data shows Draft until the Kode 6/7 page is used. The
  link back (H4) loses context.
- **Altinn / Skolenærvær**: session identities and tester readiness are shared with Skolenærvær Testing and Connected Systems
  (`TestDataTesterReadiness.razor:7-10,79`). On Test Data they occupy the default tab although they serve one workflow.
- **Schema Studio**: XML fixtures reuse it (`TestDataPage.razor:164-165`). The tab is a legitimate owner, but it is an Altinn/XML concern.
- **System Settings → Maintenance**: owns the whole-application reset. Test Data has its own Test Data-only reset (`:542-548`). That is fine,
  but the two reset texts must agree about seeds (H3).
- **Testplans**: cases link Test Data by alias and carry "Testdata (beskrivelse)" (`GuideGettingStarted.razor:200,255`). Test Data's *Used by*
  only lists catalog consumers (`TestDataPage.razor:429-443`), so a tester cannot see that a testplan uses `kode67-sok-testbarn`. Note this for
  later; it is out of scope for the redesign.

### M8. Documentation is stale
- `DocumentationCatalog.cs:128` lists the sources as "configured catalog, approved local test configuration and Schema Studio XML". It omits
  data **added in Test Data** and the **built-in seeds**. **[S]**
- The User Guide `#test-data` (`GuideSetup.razor:106-160`) covers roles, the XML fixture and mappings. It says nothing about **Add data**
  (datasets, GraphQL variables, REST templates), **built-in defaults**, **Restore built-in defaults** or **Kode 6/7**. **[S]** Add one short
  subsection.

### L1. Accessibility details
- The Add data editor renders an `h3` directly under the page `h1` when it opens above the Assets card (`TestDataPage.razor:270-273`;
  `Components/TestDataResourceEditor.razor:12`), so a heading level is skipped. It is `role="dialog" aria-modal="false"` inline (`:10`). That is
  acceptable, but the structure should put it inside the Assets section.
- "Protected" / "Not deletable" explains why only through `title` (a mouse-only tooltip) and visually hidden text (`TestDataPage.razor:368`).
  Sighted keyboard users never see the reason.
- `role="alert"` on a source problem (`TestDataPage.razor:513`) announces on every page load. Use plain text inside the card, or `role="status"`.
- `role="status"` wraps a whole region with a heading and list (`TestDataPage.razor:128`). Screen readers then read it all on each change.
- CSS variables without fallbacks: `.td-pill-info` (`TestDataPage.razor.css:115`) and `.td-muted` (`:142`). The hard-coded `#475467` in
  `.td-safety-compact` (`:83`) bypasses the theme. Contrast is otherwise fine: pills `#116329/#dafbe1` and `#6a4b00/#fff8c5`, notes
  `#57606a`.
- `TestDataResetPanel` reuses class/testid `tdr` and heading id `tdr-heading`, which the readiness component also uses
  (`TestDataResetPanel.razor:9-10`; `TestDataTesterReadiness.razor:11`). They are never on screen together today; the redesign could put them
  together. **[S]** Rename them to `tdreset-*`.
- Good, and to keep: section links use `aria-current="page"` and are keyboard focusable (`TestDataPage.razor:35`, CSS `:122`). Filters are
  `<label>`-wrapped. Row buttons carry the asset name in `aria-label`. The table has a caption and `scope`. Focus returns to the row or heading
  after a dialog (`:918-928`). Loading uses `aria-busy` (`:14`).

### L2. Loading and error states (mostly good)
- Loading uses `InlineLoading` (`TestDataPage.razor:96`). Errors use `LoadError` with Retry (`:100`), tested in
  `TestDataTesterViewTests.cs:268`. Good.
- A failed `ReloadAsync` after an action replaces the whole page with the error (`:700`, `:98`). The tester loses the open row and filters. The
  redesign should keep the list and show the error inline.
- The detail preview shows "Loading…" as a note with no live region (`TestDataPage.razor:469`).

## What exists in tests

- bUnit (`frontend/BirkNext.Web.Tests`):
  - `Pages/TestDataPageTests.cs` (8)
  - `Pages/TestDataTesterViewTests.cs` (14; `:200` pins the current tab workflow, `:249/:260` pin the Altinn-first next step, `:288` pins
    "eight parts")
  - `Pages/TestDataCatalogUiTests.cs` (6)
  - `Pages/TestDataSourcesAndStatusTests.cs` (9)
  - `Pages/TestDataSchemaStatusTests.cs` (2)
  - `Pages/TestDataBindingRemovalTests.cs` (2)
  - `Components/TestDataAssetLifecycleUiTests.cs` (14; `:83-101` restore notice. It asserts the text contains "Reset everything" and uses the
    Altinn alias `skolenaervaer-reporter-default`, not a seed.)
- Backend: `backend/BirkNext.Api.Tests/Services/TestData/AuthoredTestDataSeedsTests.cs`. It covers rules pass, levels, added once, edit kept,
  delete kept and restore (`:56-68`).
- Playwright: there is **no Test Data workflow test**. Only `BirkNext.Web.PlaywrightTests/Tests/Workflows/ContractTestingWorkflowTests.cs:119-131`
  passes through `/test-data?section=assets` (Add data → toggle). Nothing covers seeds, Restore, or the Kode 6/7 → Test Data round trip in a
  browser.
- Gaps: there is no test that a deleted seed shows the notice without a reload, no test of the notice wording per cause, no test that seeded rows
  are identifiable, and no test that the Kode 6/7 link lands on the seeded data.

## Small fixes safe without design approval

These do not change the page structure. Each needs one test change at most.

1. **Refresh the built-in flag on every reload.** In `ReloadAsync`, also read `BuiltInDefaultsRemovedAsync` (`TestDataPage.razor:697-704`). Add a
   bUnit test: delete a seed, and the notice appears without a reload.
2. **Neutral notice wording.** Replace `TestDataPage.razor:24` with: "Some built-in Test Data is missing (deleted or reset). Tests that use it have
   no data until you restore it or add your own." Update `TestDataAssetLifecycleUiTests.cs:88` and the backend comment at
   `TestDataLifecycleService.cs:366`.
3. **Kode 6/7 deep link.** Point `SecurityClassificationReview.razor:71` to `test-data?section=assets&asset=kode67-`. In
   `Kode67QuickRun.cs:64,70`, name the real control («… i Test Data → *Restore built-in defaults*»).
4. **Safety line.** Fix the contradiction in `TestDataPage.razor:18` and `GuideSetup.razor:114` (H5). Drop the duplicate `td-lead`
   (`TestDataPage.razor:17`) and its negative margin (`.css:2`).
5. **Empty state.** Plain text. Make "Add data" the primary action. Remove one of the two User Guide buttons (`TestDataPage.razor:284-289`).
   Update `TestDataPageTests.cs:107` if it pins the testids.
6. **Reset panel text.** State that data added in Test Data, including built-in Kode 6/7 data, is removed and can be brought back with Restore
   built-in defaults (`TestDataResetPanel.razor:10-12`).
7. **Restore message.** Use labels, not aliases: "Restored: Kode 6/7 – syntetiske barn, …" (`TestDataPage.razor:677`). This needs the label
   lookup from the reloaded catalog.
8. **No-context readiness text.** Change `TestDataTesterReadiness.razor:19` to "No Altinn test is set up for this environment, so there is
   nothing to check here." This is shared with Skolenærvær, so keep it English and neutral.
9. **Accessibility nits.** Make the "Protected" reason visible as text, `role="alert"` → plain text (`:513`), rename the `tdr` ids/classes in
   `TestDataResetPanel`, and add fallbacks for `--clr-info*`/`--clr-text-muted`.
10. **Docs.** `DocumentationCatalog.cs:128` sources sentence. Add a short `#test-data-built-in` subsection in `GuideSetup.razor`: what built-in
    data is, that it is editable and deletable and never overwritten, and how to restore it.
11. **Verbs.** Pick one verb, **Use**, for binding: "Use for this requirement" everywhere. Keep "Confirm it fits".

Effort: about 0.5–1 day including tests.

## Recommended redesign (needs the user's approval)

### Principle
Organise the page around what a tester comes to do, in this order:
1. **Find the data a test needs, and check it is there and approved.** This is most visits.
2. **Change it, or add their own.** Edit, duplicate, add.
3. **Bring back what BirkNext provides.** Restore built-in.
4. **Answer a request from another page.** Deep link.
5. **Altinn-specific setup.** Identities, XML fixture.
6. Rarely: sources, reset, technical documentation.

### Tabs: four become four, with different contents

| Today | Recommended |
| --- | --- |
| Overview (Altinn readiness + session identities), default | **Data** (default): the library |
| Test Data assets (n) | merged into **Data** |
| XML fixtures | **Altinn & XML**: tester readiness + session identities + XML fixtures (one workflow) |
| Requests & configuration | split: **Requests (n open)** (only shown when n > 0 or deep-linked) and **Maintenance** |

The URL keys stay compatible. `section=assets` maps to Data, `section=overview` and `section=fixtures` map to Altinn & XML, and
`section=requests` maps to Requests. Old links keep working.

### Layout sketch: Data (default)

```
Test Data                                                         [h1]
Reusable test data for your tests. Built-in data is synthetic and editable;
sensitive values are never shown.
---------------------------------------------------------------------------
[ Data ]  [ Altinn & XML ]  [ Requests (2) ]              [ Maintenance ]
---------------------------------------------------------------------------
! 2 built-in items are missing (Kode 6/7).            [ Restore missing ]   <- only when missing; neutral wording
---------------------------------------------------------------------------
[ Search name, alias, field ...              ]  [ Filters (0) v ]  [ + Add data ]
Show: (o) All  ( ) Needs approval (9)  ( ) Approved  ( ) Not used
---------------------------------------------------------------------------
v Built-in · Kode 6/7 (M01 – Gradert tilgang)      8 items · 6 draft   [ Approve all drafts ] [ Restore missing ]
  Name                                    Type              Status     Used by
  Kode 6/7 – syntetiske barn              Dataset           Draft      Kode 6/7 page   [Approve] [Edit] [...]
    kode67-barn · Built-in · Edited
  Kode 6/7 – saksbehandlere               Dataset           Approved   Kode 6/7 page   [Edit] [...]
    kode67-saksbehandlere · Built-in
  Kode 6/7 – searchBarn på B999-96        GraphQL variables Draft      –               [Approve] [Edit] [...]
  ...
v Built-in · Skolenærvær / Altinn                  2 items             (protected values; see Altinn & XML)
  Skolenærvær default reporter            Identity          Approved   Connected Systems  [Edit] [...]
> Your data                                        5 items · 1 draft
> Deprecated                                       1 item                                   <- collapsed, history
---------------------------------------------------------------------------
[...] = Duplicate · Deprecate · Delete (Delete says: "Built-in: you can restore it later")
```

Expanded row (the details panel, under the row):

```
  Value            4 rows · birkId, navn, barnRegistreringId, sikkerhetsnivaa, ...   [ Show values ]
  Description      Fire syntetiske barn i serien B999-96xx ...
  Used by          Kode 6/7 page (Kjør alle tester) · Testplan "M2LB – Kode 6/7 – manuell"
  Status           Draft — approve to let tests use this version          [ Approve this version ]
  > Technical details   (version, provenance, schema, contract rules, capabilities, snapshot ids)
```

### Altinn & XML

```
Ready for Altinn tests?  Reporter ✓  Child ✓  XML fixture: missing     [ Generate XML fixture ]   <- one next step
> Readiness in detail (eight parts)                                                                <- collapsed
Session test identities   (unchanged panel)
XML fixtures              (unchanged XmlFixturePanel, auto-draft notice stays)
```

### Requests (only when open or deep-linked)
The consumer request card is shown first, with matches and **Use for this requirement**. Below it is the list of open requirements with
Status/Consumer filters. **Candidates from source evidence** moves here because they are how a request gets resolved. Candidates are collapsed
when there is no open request.

### Maintenance
- **Built-in defaults**: one card per seed set. It shows the set's label, "8 of 8 present", or "2 missing: …" with **Restore missing**. When
  everything is present it reads "Everything is present". Restore is always reachable here, not only after a reset.
- **Sources & data sets**: unchanged content, collapsed.
- **Reset Test Data only**: with the corrected seed text.
- **Technical documentation**: the inventory (collapsed), and one User Guide link.

### What moves, merges, goes away, stays

| | |
| --- | --- |
| **Moves** | Readiness + session identities → Altinn & XML. Candidates → Requests. Approve → the row and the details panel's status line. |
| **Merges** | Overview counts → the "Show:" quick filters with counts, plus the per-group summaries. Assets and Overview → Data. |
| **Goes away** | The duplicate `td-lead`. The second User Guide button in the empty state. The "Approval is independent…" paragraph (moves to the Guide). Always-visible nine selects (they move behind "Filters (n)"). The capability tags and version hashes in the default details (they move into Technical details). The Altinn-only "Next step" on the default tab. |
| **Stays** | All backend contracts and rules: editable/deletable seeds, add-missing only, approval per version, safe summaries. Add data editor. Lifecycle dialog. Deep links (`asset`, `consumer`, `role`, `create=xml`). Error/Retry. Focus return. Table semantics (caption, `scope`, `aria-label`s). |

### Data needed from the backend
The frontend must know which assets are built-in and to which set they belong. It must not guess that from alias prefixes.
- Extend `GET api/test-data/built-in-defaults` (`TestDataController.cs:26-27`) to return
  `{ removed, sets: [{ key, label, aliases, missing }] }` from `AuthoredTestDataSeeds.Seeds`/`Missing()`. Include the protected Altinn defaults as
  a set from `ProtectedTestDataDefaults`.
- Add `POST api/test-data/built-in-defaults/restore?set=kode67` for per-set restore. Without `set`, it restores everything (today's
  behaviour).
- Add a derived `BuiltInSet` (key/label) to `TestDataAssetSummary`, or join it client-side from the call above. Add `Edited` (version > 1 for a
  seed).
- Optional, later: testplan usages in *Used by* (M7).

## Implementation plan (after approval)

1. **Backend** (0.5 day): built-in set listing and per-set restore in `AuthoredTestDataSeeds`, `TestDataLifecycleService` and
   `TestDataController`. Tests go in `AuthoredTestDataSeedsTests.cs`: the set listing, per-set restore, and an edited seed reported as edited and
   kept on restore.
2. **Data tab** (1–1.5 days): split `TestDataPage.razor` into `TestDataLibrary.razor` (search, quick filters, collapsible filters, grouped table)
   and `TestDataAssetDetails.razor` (plain facts plus a Technical details disclosure). Approve goes in the row. Status messages appear next to
   the row (inline `role="status"` in the row) as well as at the top.
3. **Altinn & XML / Requests / Maintenance tabs** (0.5–1 day): move the existing components unchanged. Add a `BuiltInDefaultsCard.razor`. Map
   section keys (`overview`/`fixtures` → `altinn`, `assets` → `data`).
4. **Kode 6/7 link + texts** (0.25 day): link to the Kode 6/7 group anchor (`test-data?set=kode67`). Update the Norwegian text to name
   *Restore built-in defaults*.
5. **Docs** (0.25 day): `GuideSetup.razor` built-in subsection and the new tab names, and `DocumentationCatalog.cs:128`.
6. **Tests**:
   - bUnit: rewrite `TestDataTesterViewTests.cs:200,249,260,288` for the new default tab. The Altinn next step moves to the Altinn & XML tab, and
     "eight parts" becomes collapsed.
   - Update `TestDataPageTests.cs:107` (empty state) and `TestDataAssetLifecycleUiTests.cs:83-101` (notice wording, seed set).
   - Add new bUnit tests:
     - seeded rows grouped and labelled "Built-in", with Edit/Delete present;
     - Approve in the row;
     - per-set Restore;
     - notice appears after delete without a reload;
     - `section=assets|overview|fixtures` map correctly;
     - the Requests tab is hidden at zero but shown on a deep link.
   - Playwright: one new `TestDataWorkflowTests` (isolated stack, App_Data isolation as in the other workflow tests):
     - open Kode 6/7 → follow the edit link → land on the Kode 6/7 group;
     - edit `kode67-saksbehandlere` → the version shows *Edited*;
     - delete `kode67-sok-testbarn` → the notice appears → Restore missing → the row is back and the edit is kept.
   - Keep `ContractTestingWorkflowTests.cs:119-131` working (testids `td-add-data`, `td-asset`, `td-toggle` stay).

**Effort:** small fixes about 0.5–1 day. Redesign about 3–4 days including tests, a browser walkthrough and docs. Most of the risk is in the
existing bUnit tests that pin the current tab workflow, not in new logic.
