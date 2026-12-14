# Infrastructure (Terraform) UX audit — 2026-12-14

Trigger: the user asked to «Show QA related information, URLs, other details etc., using BirkNext.Ui» on Source Analysis › Quality Evidence ›
Infrastructure (`/source-analysis?area=quality-evidence&view=infrastructure`), as a full overhaul like System Diagnostics
(`docs/testing/diagnostics-ux-audit-2026-12-13.md`). The same day the user decided: **«Don't show production infrastructure.»**

Branch `feature/infra-overhaul` (worktree `BirkNext-wt-infra`), from 2c170f58.

## What the page was

| Part | Problem |
|---|---|
| Navigation | Twelve views in `SourceViewNav` (Overview, Resources, Dependencies, Identity & RBAC, Networking, Messaging, Datastores, Observability, Variables, Evidence, Automation & checks, Changes). Too many to scan; wraps on a phone. |
| Overview | A `dl` of counts (resources, types, bindings, environment references, unresolved) and a second `dl` for automation. No headline, no tone. |
| QA information | None. A tester could not see which host names, URLs or Key Vaults QA has, whether QA is closed to the internet, or whether the Target Environment points at the right address. Environments were only a column in the Variables table. |
| Addresses | Not read. Host names, custom domains and URLs were plain settings (or not recorded at all), and an address built from `"shop-${var.environment}.example.test"` had no per-environment value. |
| Production | Shown like every other environment: prod names, hosts, Key Vaults and `prod.tfvars` values on several views. |
| UI kit | 7 bare tables, 8 local pills, 5 raw buttons (UI template baseline). Page-local disclosure buttons for settings and automation rows. |

## What it is now

### Analyzer (v5)

`TerraformEvidenceProvider` (InfrastructureAnalyzer v5, `InfrastructureAutomationText.AddressAnalyzerVersion`):

- **Address settings** (`hostname`, `host_name`, `fqdn`, `custom_domain`, `default_hostname`, `gateway_url`, `*_url`, `*_endpoint` …, never a sensitive key)
  are recorded with area «Address»: the literal value, or `computed: <expression>` (quotes removed, ≤160 chars). Never a made-up URL.
- **Per environment:** for root-module resources whose address uses `var.`/`local.`, each environment's tfvars resolves it into
  `EnvironmentSettings` (e.g. QA `shop-qa.example.test`, TT02 `shop-tt02.example.test`, basis `tfvars infra/qa.tfvars`).
- **IP restrictions** are counted (`ip_restriction.rules = 2`), never listed (the addresses are not shown).
- `terraform.workspace == "tt02"` names an environment; `tt02`/`at22` normalize to Test.
- Analyses from before v5 say on the page: «Re-import the Terraform ZIP to see host names, URLs and IP restrictions per environment.»

Tests: `BirkNext.Api.Tests/Services/SourceAnalysis/Evidence/InfrastructureAddressEvidenceTests.cs` (synthetic «shop» Terraform, qa/tt02/prod).

### Production is not shown

`shared/InfrastructureProductionRule.cs` — `InfrastructureProduction` — is the one rule:

- **Production** = an environment of kind Production or a label with a marker (`prod`, `production`, `prd`, `live`), and anything whose name,
  file path, variables, settings or expression carries a marker. **Ambiguous counts as production**: a token that starts or ends with
  `prod`/`prd` (`prod01`, `appprod`, `stshopnonprod`, `product`). `preprod`/staging are not production.
- Removed: production resources (environment, only-production names, a prod folder, a marked name/file/module path), production names and
  addresses on kept resources (their QA/TT02 values stay), marked modules, variables, values, locals, outputs, dependencies, access
  assignments, endpoint injections, remote states, scripts and checks, diagnostics and limitations; and outside Infrastructure: Terraform files,
  entries and conflicts in Configuration, Terraform configuration values with a production role, Terraform file-role examples, production
  environment mappings and cross-domain links.
- `IqrSourceEvidenceController` applies it **at read time** (GET snapshot and the upload response): the stored analysis stays complete; the
  API never sends production infrastructure. The page applies the same rule again (idempotent: an already filtered result is returned as is).
- The page says one line with a tooltip: «Production is not shown.» and «N resources hidden because they may belong to production.»
  There is **no switch** to reveal it. A production Target Environment is never compared.

**The rest of the snapshot (second round, branch `feature/infra-prod-filter`).** Every other part of what the API sends goes through
`ProductionScrub` (same shared file), applied by the result filter `[ProductionNotShown]` (`BirkNext.Api/Filters`) on the read endpoints:
all of `api/source-analysis` (snapshot, upload response, list, scope, schemas, code risk, environment values — production candidates are
never offered), `api/technology-coverage`, and Pipeline Review's sources, review, probe and compare. Write endpoints and Pipeline Review
testplans/record are not filtered, so ids a client sends back stay the stored ones.

- An identifier (has `-`, `.`, `/` or `:`: host, URL, resource or service connection name, file path, dictionary key) whose whole segments
  say production (`prod`, `production`, `prd`, `prods`, `live`, `prod01`; camelCase split, so `appsettings.Production.json` counts and
  `ProductService` does not) becomes «[production, not shown xxxxxx]» (a short hash keeps names distinct; a file is counted, never named).
- An object of a production environment (CI/CD stage or deployment, configuration entry, configuration value) keeps its name, key and file
  but loses every value: URLs, variables, values, service connections. Production names in environment lists are replaced.
- Plain words stay: a stage «Deploy to prod» is still a stage. Enum names, dates, Guids and numbers are never touched (the result has the
  same types). The stored analysis is unchanged.
- Each section that lost something gets «Production is not shown.» in its limitations; the shared `SourceDomainHeader` (Configuration,
  CI/CD, Contracts) then shows that line with a tooltip.

Tests: backend `SnapshotProductionScrubTests` (a full upload analysis of a synthetic project with appsettings.Production.json, a prod
pipeline stage with environment, URL and service connection, a README and prod tfvars: nothing production in any section, QA stays, stage
name stays, counts and types kept, idempotent, the filter on an arbitrary result); bUnit `ProductionNotShownUiTests` (Configuration and
CI/CD markup without production, the notice and its tooltip, no notice when nothing was removed).

### Page

`Components/SourceDomains/InfrastructureWorkspace.razor` + `Services/InfrastructureEnvironmentPresentation.cs`, BirkNext.Ui only:

- **Header and summary:** the existing domain header; «Production is not shown.» (kit Tooltip); collapsed «How to read this page» (kit Details,
  quiet); a kit `StatusSummary` whose headline is computed from the same counts as its tags — «7 resources declared in Terraform, 3 environments
  — QA: 2 address(es)» with «· partly read» when the analysis is partial (status Warning, never green: declared is not verified). Tags:
  resources, environments, addresses, computed, unresolved, hidden.
- **Four kit Tabs:** *Per environment* (default), *Resources*, *Access & network*, *Evidence & changes*. The twelve old views are folding kit
  Details groups inside them. Old deep links keep working: `tab=` takes a new key or an old view (`identity`, «Identity & RBAC», `networking`,
  `variables`, `automation`, `changes` …) and opens the tab and its group (`InfrastructureEnvironmentPresentation.Resolve`).
- **Per environment:** QA first, then TT02/test, staging, development, local, others, and «Not tied to an environment» last. QA is open; a
  person's open/closed choice on every group is kept across tabs. Per environment:
  - *How we know* (tfvars file, folder, workspace, resource name);
  - the **comparison** with the Target Environment(s) of the same environment (by type, or by a name token such as «Shop TT02»), Frontend URL
    and API base URL, by the shared `SourceInfrastructureComparer.Evaluate` (the same host normalization as Integrations): «Matches»,
    «Differs» (configured and declared both shown), «Not configured», «Computed only», «Nothing declared»;
  - six groups: *Addresses*, *What runs there*, *Messaging and data*, *Access*, *Reachability*, *Secrets (names only)*. Each fact is a kit
    CheckRow: name, kind, value, «Declared in Terraform» / «Computed» / «Derived» (each with a tooltip), and the detail with file:line.
  - *Reachability* is one plain tester line per setting, e.g. «app-shop-qa may only answer from listed networks, e.g. the office network or
    VPN» (IP restrictions), «… only answers inside its private network: test from the office network or VPN» (public access off), private
    endpoints, VNet integration, internal ingress, network rules.
  - *Secrets*: Key Vault and secret names only. Values are never read by the analyzer, and anything secret-shaped (`AccountKey=`, SAS `sig=`,
    tokens, private keys, long opaque strings) is masked as «[masked: looks like a secret]» on every tab.
  - *Derived* addresses: App Service / Functions `https://<name>.azurewebsites.net`, API Management `https://<name>.azure-api.net`, only for a
    plain literal name, labelled «Derived: … Not declared; a custom domain or access restriction may apply.»
- **«Use as QA URL…»** (or «Use as QA API URL…» for API-like resources; the label follows the environment): only on declared or derived
  literal addresses, never on computed ones; disabled with a reason when the Target Environment already uses it. It asks in the kit confirm
  dialog (title «Use as QA URL?», the address, the current value, the file:line, «that does not prove it answers»). Only «Use this address»
  saves, through `IFrontendAnalysisSettingsService.SaveAsync` (the Target Environment editor's own save; a save conflict reloads and says so).
  Cancel changes nothing.
- **Resources:** all declarations (kit Select category + kit SearchInput, «N of M shown», kit Table, settings behind a kit Button), kinds,
  static dependencies and remote state, messaging, datastores, observability.
- **Access & network:** access assignments (kit Table), identities and secret stores, networking, reachability across environments.
- **Evidence & changes:** modules, providers, backends, versions, evidence providers, excluded files; variables and outputs (masked);
  automation & checks; changes since the previous analysis (production filtered from both sides). Analyzer details stay below every tab.
- **No flicker:** the first render waits for the Target Environments (kit Spinner); a Target Environment saved elsewhere refreshes the
  comparison quietly; the content stays.
- **No horizontal scroll at 390 px:** tables scroll inside the kit `.ui-table-wrap`; everything else wraps.
- **No network calls:** BirkNext only reads the stored analysis of the ZIP. Nothing on this page contacts an environment.

UI template baseline for the file: bare-table 7 → 0, local-pill 8 → 0, raw-button 5 → 0. No kit additions were needed (StatusSummary, Tabs,
Details, CheckList/CheckRow, FactRow, Table, SearchInput, Select, Tag, Badge, Tooltip, Alert, EmptyState, Spinner, Icon, confirm dialog).

## Tests

- bUnit `BirkNext.Web.Tests/Components/InfrastructureWorkspaceOverhaulTests.cs` (synthetic qa/tt02/dev/prod evidence): per environment QA
  first then TT02; declared/computed/derived with file:line, computed never offered as a URL; secret masking; production absent from the
  markup on all four tabs (names, hosts, Key Vaults, prod folder, ambiguous `stshopnonprod`, `app-shop-prd01`) and the notice and hidden count;
  ambiguous markers; headline from the counts; Matches / Differs (both shown) / Not configured / Nothing declared, no production target;
  «Use as QA URL…» asks first, Cancel saves nothing, yes saves; old deep links (theory over ten values); open/closed kept; re-import and partly
  read notes; kit-only markup (tables in the kit wrapper, kit buttons and Details), collapsed «How to read», tooltip on the notice; no
  Target Environments → nothing to save. Existing tests moved to the new structure (InfrastructureAutomationUiTests,
  SourceEvidenceDomainsUiTests, SourceAnalysisReviewTests, SourceAnalysisHierarchyTests).
- Backend `InfrastructureAddressEvidenceTests` (address settings, per-environment values, IP rule count, workspace environments,
  `Production_never_leaves_the_api` incl. idempotence, ambiguous markers).
- Playwright `InfrastructureWorkspaceWorkflowTests` (journey data `journey-data/infrastructure-workspace/`, synthetic, zipped at test time):
  import; Per environment opens on QA, TT02 second; production absent from the upload's infrastructure evidence and from the workspace on
  every tab; the stand-in QA Target Environment is «Not configured»; «Use as QA URL…» asks, Cancel leaves the stored settings unchanged, Use
  saves and the comparison turns «Matches»; `tab=identity` opens Access & network; no horizontal scroll at 1440 and 390 px; StableRender;
  screenshots `infra-per-environment-1440.png`, `infra-use-as-qa-confirm.png`, `infra-per-environment-390.png`, `infra-resources-390.png`.
  Written and built; not run in this round (run: `scripts\run-workflow-tests.ps1 -Classes InfrastructureWorkspaceWorkflowTests`).

## Guide

- User Guide › Testing › Quality reviews: «Infrastruktur (Terraform)» (`#infrastruktur`, Norwegian), including that production is not shown.
- How-to «Slik tester du teknisk» › 19 «Finn QA-adressene fra Terraform» (`#finn-qa-adresser`).
