# System Settings › Test Planning — UX audit and overhaul (2026-12-13)

User: «I think the Test Planning page also needs a FULL overhaul. See the long tab names. Too much text.»

Address: `/admin/system-settings?section=manual-testing&tab=…` (`section=test-planning` now opens it too).

## Findings (before)

| # | Where | Problem |
|---|-------|---------|
| F1 | Tabs | The labels were long, for example «Manual Testing dashboard (Testoversikt)» and «Shared and protected test plans». They wrapped at 390 px. They were raw `<button>`s, not the kit Tabs. |
| F2 | Every tab | A paragraph-long intro sat above every control. |
| F3 | Dashboard tabs | Five dense columns side by side (Sections, Key figures 12, Charts 12, Follow-up 4, Display 3). |
| F4 | Dashboard rows | Each row had a bold name, a one- or two-line description, «Position: …» and ↑ ↓ buttons. The result was a wall of text. |
| F5 | Dashboard groups | «All on» and «All off» were two buttons in every column header. |
| F6 | KPI tiles | A section of paragraphs. Each tile had ↑ ↓, Edit and Remove buttons, and a bare «No tiles…» line. |
| F7 | Save | It was far below, in a page-local sticky bar. A disabled Save did not say why. «Restore defaults…» asked inline with page-local text. |
| F8 | Language | The page chrome is English and the item names are Norwegian. That is correct: testers see the item names. It was hard to read only because both languages sat in long sentences on every row. |
| F9 | Other tabs | Templates had a long intro, every template open with three buttons, and a raw checkbox switch. Sharing had two raw buttons and a long origin line. Classification had a long hero text and a page-local footer. |
| F10 | Duplication | Manual and Technical already shared one card (`Part`). This stays. |

## Changes (after)

### Kit (BirkNext.Ui) — new and extended components, each with a UiGallery entry and bUnit tests

- **`MenuButton`** (new): a WAI-ARIA menu button.
  - Arrow keys open the menu and move between items, skipping disabled ones. Enter or Space chooses. Escape and Tab close it and give focus back to the button. A click outside closes it.
  - The items stay in the DOM while the menu is closed.
  - `menuitemradio` items show which one is checked.
  - A disabled item is `aria-disabled` and says why in its tooltip.
  - `OnTriggerKey` hands the arrow keys of the closed button to the caller.
- **`ReorderList<TItem>`** (new): one handle per row, using the kit icon `ArrowsUpDown`.
  - The row can be moved by dragging it, by Arrow Up/Down on the handle (Home/End move it to the top or bottom), or with a Move menu on click (for touch users).
  - Each move is announced in a polite live region, and focus stays on the moved handle.
  - The list never reorders itself. It reports `ItemsChanged`, so it cannot flicker.
  - The text is English or Norwegian.
- **`Details.Actions`** (extended): controls at the end of the summary line, outside `<summary>`. They do not toggle the group, and they stay visible while it is closed. With `Actions`, the extra attributes go on the wrapper.

### Per tab

| Tab (key) | Label (tooltip says the rest) | Changes |
|---|---|---|
| `overview` | Manual dashboard | One line, and «How it works» starts closed. A live preview (kit StatusSummary): «Preview: 24 of 35 parts on», then «4 of 12 key figures», «6 of 12 charts»…, unsaved changes included. One list of collapsible kit groups: Sections, Key figures, Charts, Follow-up, Display (Sections and Key figures start open). Compact rows: a kit Switch, the Norwegian name, and an ⓘ kit icon with the description in its tooltip. An «Unsaved» tag marks a changed row. «All on / All off» is in each group's kit menu. «Brukerhistorier» moves with one kit «Move» menu, and its place is a tag only when it is not the default. **Order of the top row**: a kit ReorderList that edits the same `KpiOrder` «Tilpass oversikten» stores, saved with «Save changes». KPI tiles are their own closed group, with a kit EmptyState and «Add tile». Each tile has an ⋯ menu (Edit, Remove), and «Restore default tiles» is in the group menu. A sticky kit ActionBar shows «N unsaved changes · 2 switches, 1 position, top-row order», or why Save is disabled. It also holds Discard and «Restore defaults…», which asks in the kit confirm dialog. |
| `technical-overview` | Technical dashboard | The same component with `Part="technical"`: no second copy, no top-row order and no tiles. Restore resets only Technical's board. |
| `plans` | Grouping & templates | Grouping: one line, «How it works», kit Radio rows with the description in a tooltip and a «Recommended» tag. Templates: one line, «How it works», a kit Switch for «Show archived». Each template is a closed kit Details row showing the name, a kind tag and a suite-count tag, with an ⋯ menu (Edit, Duplicate, Archive or Restore). The editor saves through a kit ActionBar with a disabled reason. |
| `sharing` | Shared plans | One line, and «How it works» (with the import link). The state is a kit Tag. The origin is one short line, with the default path in a tooltip. The problem is a kit Alert. A kit ActionBar holds Save, «Use the default…» and «Check again». The inline confirmation is a kit Alert with kit Buttons. |
| `classification` | Classification rules | One line, and «How it works». The footer is a sticky kit ActionBar with a summary and a disabled reason. Everything else is unchanged; that card was redesigned on 2026-12-04. |

The URL tab keys are unchanged. Short aliases work too: `tab=manual|technical|grouping|templates|shared|rules`, and `section=test-planning` opens the section.

### Rules checked

- **Language:** the chrome is English. Dashboard part names, slot names and template names stay Norwegian, as testers see them. The Norwegian guide (GuideHowTo) says «testplan».
- **Kit only:** no new raw buttons. The raw-button baseline went down: SystemSettings 12 → 11 and ProtectedPlanSharingSettingsCard 2 → 0. Icons come from the kit (`ArrowsUpDown`, `InformationSquare`, `Eye` / `EyeSlash`, `ArrowUndo`, `Checkmark`, `XMark`, `Files`, `Archive`, `Pencil`, `Trash`). No ↑ ↓ buttons and no glyph icons are left.
- **Layout:** setup sits above the action. The preview and the groups come first, then the sticky ActionBar. Notices and errors sit right above the bar.
- **390 px:** the rows wrap and the menus are capped at `100vw - 2rem`. The Playwright journey checks every tab for horizontal scroll.
- **No flicker:** every Details is bound to reported state (`Open` + `OpenChanged`). ReorderList and MenuButton never change state on their own events.
- **Behaviour and storage:** the same API, the same keys (`Visible`, `Slots`, `KpiOrder`, `Tiles`, `PlanStructure`) and the same reset flags. The only new edit path is `KpiOrder` from System Settings, which uses the existing request field that Testoversikt already sends.

## Tests

- **bUnit, `ManualTestingDashboardSettingsCardTests`:** the existing intents are kept and updated for the new markup. All on/off now goes through the group menu, Move goes through the menu, and restore goes through the kit confirm. New tests cover:
  - grouped rows in kit Details;
  - no inline description and no «Position:» line;
  - preview counts that follow unsaved edits;
  - keyboard reorder saved as `KpiOrder`;
  - the save-bar summary and its disabled reason;
  - a disabled menu item that says why;
  - restore defaults per board, with what is kept;
  - KPI tiles as a closed group with an empty state.
- **bUnit, `SystemSettingsScenarioClassificationTests`:** short tab labels with tooltips (kit Tabs), and the `section=test-planning&tab=shared` alias.
- **bUnit, `UiTemplate/MenuAndReorderKitTests`:**
  - MenuButton: semantics, choose and close, disabled items, keyboard, radio items.
  - ReorderList: handles and labels, arrows, Home and End, the Move menu, drag and drop, Norwegian text.
  - Details.Actions.
- **Playwright, `TestPlanningSettingsWorkflowTests` (new, not run):** on a real M2LB import it:
  1. checks the short tabs;
  2. switches `metric.approved` off;
  3. moves the third top-row card up with Arrow Up on its handle;
  4. saves;
  5. checks Testoversikt's `mto-kpis` order;
  6. checks for horizontal scroll at 390 px on all five tabs;
  7. takes screenshots;
  8. restores the setup.
- **Playwright, `SeedingWorkflowTests`:** template actions now open the row menu first, and «Show archived» is the kit Switch.

## Open / not verified

- The tests were not run («Don't wait for tests»). BirkNext.Web (`--no-incremental`), BirkNext.Web.Tests and the Playwright project compile.
- Arrow keys on a closed ReorderList handle are not `preventDefault`ed, so the page may scroll by a line as the row moves. Focus returns to the handle.
- HTML5 drag does not fire on touch screens. Touch users reorder with the handle's Move menu.
