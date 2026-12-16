namespace BirkNext.Web.Services;

/// <summary>One guide topic: a section of the User Guide with its group, search keywords and the anchors that sit inside it.</summary>
public sealed record GuideTopic(string Id, string Title, string Group, string Keywords, params string[] Anchors)
{
    public string Href => UserGuideContent.Href(Id);
    public bool Owns(string anchor) => Id.Equals(anchor, StringComparison.OrdinalIgnoreCase) || Anchors.Contains(anchor, StringComparer.OrdinalIgnoreCase);
}

/// <summary>A task card: what the workflow is for, when to use it, and the real feature it opens.</summary>
public sealed record GuideTaskCard(string Title, string Purpose, string When, string Href, string OpenLabel, string GuideId);

/// <summary>A status word as the product uses it. <see cref="Tone"/> is a <c>status-chip-*</c> suffix; the word itself carries the meaning.</summary>
public sealed record GuideStatusTerm(string Term, string Tone, string Meaning, string NotTheSameAs);

public sealed record GuideGlossaryEntry(string Term, string Definition);

/// <summary>A troubleshooting entry: the symptom a tester sees, the usual cause and the feature that resolves it.</summary>
public sealed record GuideTroubleshootingEntry(string Problem, string Cause, string Action, string Href, string OpenLabel);

/// <summary>
/// Structured content of the User Guide: topics (navigation and search), task cards, the canonical status reference, glossary and
/// troubleshooting. The prose lives in the guide section components; every anchor named here exists literally in a guide source file
/// (checked by Documentation Health and by the guide tests).
/// </summary>
public static class UserGuideContent
{
    public const string Route = "/user-guide";
    public static string Href(string anchor) => $"{Route}#{anchor}";

    /// <summary>Target Environment tabs open on the active environment, so a guide link keeps the current environment context.</summary>
    public static string TargetEnvironmentTab(string tab) => $"/admin/system-settings?section=target-environments&tab={tab}";

    public const string GettingStarted = "Getting started", ProjectEvidence = "Project & evidence", TestSetup = "Test setup",
        Testing = "Testing", Reviews = "Code & data reviews", IntegrationE2E = "Integration & E2E", Governance = "Review & governance", VersionsWorkspace = "Versions & workspace", Reference = "Reference", HowTo = "Slik tester du";

    public static readonly IReadOnlyList<string> Groups = [HowTo, GettingStarted, ProjectEvidence, TestSetup, Testing, Reviews, IntegrationE2E, Governance, VersionsWorkspace, Reference];

    public static readonly IReadOnlyList<GuideTopic> Topics =
    [
        new("howto-relationship-review", "Gjennomgå relasjoner", HowTo, "relationship review source evidence analyze relationships decisions conflicts suggestions history requirements user stories APIs contracts tests"),
        // 2026-12-12 (user: «How to manual test and How to technical test … every possible journey … easy to understand … colourful»): step-by-step
        // journeys from import to export, built with BirkNext.Ui StepList. Keep them current with every change to a page they describe.
        new("how-to-manual-test", "Slik tester du manuelt", HowTo, "slik tester du manuelt steg for steg testerreise how to manual test step by step journey import find plan write approve run retest report export azure devops share json archive move tester beginner brukerhistorier user stories ny import new import fullført nå prosjekt og testmiljø i toppen context bar velg prosjekt bytt testmiljø header",
            "prosjekt-og-testmiljo", "mt-import", "mt-find", "mt-plan", "mt-write", "mt-approve", "mt-environment", "mt-run", "mt-retest", "mt-report", "mt-export", "mt-share", "mt-tidy", "mt-changes", "mt-stories", "mt-after-import"),
        new("how-to-technical-test", "Slik tester du teknisk", HowTo, "finn qa-adressene fra terraform qa adresser infrastruktur slik tester du teknisk steg for steg testerreise verktøy innlogging how to technical test step by step journey verktøy tools api graphql rest sign-in auth client credentials api key token proxy attended unattended integration performance frontend pipeline trivy msdo dependency renovate developer report export lukke brukerhistorie lukkesjekk story closure check close user story gateway proxy røyktest yarp github git credential manager pull request issue actions runs",
            "tt-import", "tt-overview", "tt-find", "tt-plan", "tt-environment", "tt-signin", "tt-plans", "tt-aqr", "tt-iqr", "tt-ptr", "tt-fqr", "tt-pipeline", "tt-messaging", "tt-dependency", "tt-developer", "howto-developer-test-review", "tt-results", "tt-export", "tt-trouble", "tt-stories", "tt-after-import", "finn-qa-adresser", "tt-story-closure", "tt-gateway", "tt-github"),
        new("how-to-testplans", "Alle typer testplaner, og slik kjører du de automatiserte", HowTo, "alle typer testplaner automatiserte før etter kjøring testdata testplan kinds seeded protected felles shared archived automated before after run check test data testdata birkid anand us 52881 us 51990 kode 6/7 skolenærvær renovate ytelsestest sikkerhetstest personverntest universell utforming",
            "tp-kinds", "tp-seeded", "tp-testdata", "tp-automated", "tp-lifecycle", "tp-always", "tp-implementation-evidence", "tp-traceability-suggestions"),
        new("how-to-code-risk-review", "Code Risk Review", HowTo, "code risk review kildegjennomgang source analysis baseline findings coverage evidence rule results recommendations change risk",
            "tp-code-risk-review"),
        new("howto-parquet-quality-review", "Slik gjennomgår du et Parquet-datasett", HowTo, "parquet dataset quality review local file contract validation findings coverage schema baseline save evidence target environment",
            "tp-parquet-quality-review"),
        new("how-to-ai-change-review", "Vurdere konsekvensene av en endring", HowTo, "change impact review ai change auditor affected requirements tests regression scope risk analysis suggestions coverage gaps",
            "tp-ai-change-review"),
        new("howto-documentation-drift", "Sammenligne dokumentasjon", HowTo, "documentation drift documentation comparison authored generated evidence findings checked coverage changes versions",
            "documentation-drift"),
        new("howto-task-alignment", "Gjennomgå oppgavekoblinger", HowTo, "task alignment task to specification requirements direct links possible deviation needs review task coverage test focus"),
        new("howto-azure-environment-analysis", "Vurdere miljøobservasjoner", HowTo, "environment observations azure read only target environment access subscription scope findings limitations snapshot resources evidence"),
        new("overview", "What BirkNext does", GettingStarted, "introduction home purpose quick start tasks"),
        new("start-here", "Start here", GettingStarted, "first time onboarding steps order setup path windows tester package zip extract start-birknext exe launcher connection code browser start stop data folder",
            "tester-package"),
        new("concepts", "Core concepts", GettingStarted, "applicability coverage quality evidence maturity snapshot provenance analyzer provider engine extension dashboards dashbord oversikter overview testoversikt nøkkeltall key figures tiles trenger oppmerksomhet needs attention vis alle oppdatert refresh statusstolpe seksjoner", "dashboards"),
        new("getting-started", "Import a project", GettingStarted, "import zip archive package demo project documents modules artifact candidates selection workspace project selector choose switch project dropdown current project",
            "project-inputs", "project-import", "multiple-documents", "sample-project-discovery", "current-workspace", "project-selection", "workspaces"),
        new("project-quality", "Project Dashboard and the next action", GettingStarted, "project quality dashboard next action recommendation metrics execution evidence score stage workflow imported reviewed tested"),
        new("system-understanding", "System Understanding (the system under test)", GettingStarted, "system understanding systemforstaelse systemforståelse flow how the system works step by step data contracts business rules what to test guide revision review publish evidence class"),
        new("manual-testing", "Manual testing", GettingStarted, "manual testing kjent avvik known deviation spec mismatch spesifikasjon avviker feil i spesifikasjonen venter på svar workspace discover understand plan prepare export azure devops test plans execute execution outside birknext view functional tester test scenarios what to test test data coverage azure devops test plans test case no frontend xsd manuell testing testscenarioer protected permanent beskyttet m03 admin share sharing deling delt mappe folder import importer plan file json delt av del testplan shared plan read-only copy kopi ny versjon reset tilbakestill tag merke merk som teknisk testplaner manuell og teknisk rename endre navn priority prioritet comments kommentarer testdata screenshot skjermbilde attachment vedlegg paste kildegrunnlag kildescenarioer source change bekreft norwegian norsk translation test case status utkast klar for gjennomgang venter på svar godkjent for kjøring utelatt trekk tilbake godkjenning ta med igjen bytt status statusflyt kinds of test plans ordinary vanlig seeded seedet hent på nytt fra birknext refetch seeding how seeding is applied seed seeded data restore built-in defaults fresh installation archive arkiver slett delete gjenopprett blocker blokkert av forutsetning før du starter manual vs technical rules scenario classification klassifiseringsregler teknisk manuell rule pattern default rules uten modultilknytning grouping gruppering testplanstruktur structure template mal fra mal suites testplanstatus plan status klar for kjøring under arbeid gjennomført testgjennomføring kjør run result resultat bestått feilet blokkert testrunde test round retest ny testrunde testrapport report rapport html json markdown last ned download fjern fjernet fjern fra testplanen remove slett delete ta med igjen erstattet nytt testtilfelle new test case ny testgruppe new group plassering placement alle testplaner plan menu flytt til teknisk testing flytt til manuell testing move wrong workspace feil arbeidsområde twin tvilling arbeidsområde eksporter som json export importer som egen testplan own copy ny teknisk testplan automatisert verktøy", "test-case-status", "remove-or-delete", "plan-menu", "plan-status", "case-execution", "test-rounds", "test-report", "case-classification", "technical-twin", "spec-vs-ui", "testplan-kinds", "seeding", "testplan-tags", "testplan-json", "manual-technical-rules", "testplan-grouping-templates", "module-choice", "testoversikt-settings"),
        new("integration-testing", "Integration testing", IntegrationE2E, "integration testing integrations topology connection journey declared journey systems and steps test suite prepare suite integration quality review iqr verify possible matches source evidence"),
        new("technical-testing", "Technical testing", GettingStarted, "technical testing workspace technical tester discover assess configure prepare verify investigate frontend ui api contract integration journey performance critical e2e static runtime result evidence configuration target environment stale out of date teknisk testing teknisk testoversikt settings innstillinger flere tall på tvers av moduler cross-module velg modul utviklertestgjennomgang developer test review godta forslaget dekket avanserte verktøy advanced tools",
            "developer-review", "tt-advanced-tools", "project-extension-cards"),
        new("test-plan-suggestions", "Test Plan Suggestions", GettingStarted, "test plan suggestions test plan test suite test case draft proposal review snapshot delivery comparison regression export azure devops testplan testsuite testtilfelle leveranse"),
        new("recommended-workflow", "Review decisions on Project Dashboard", GettingStarted, "recommended workflow next step next action review decision approve reviewed with gaps save workspace", "review-decisions"),

        new("project-model", "Project model and binding", ProjectEvidence, "project logical system package bind binding role required optional bound ready partial conflict source-only docs-only contract infrastructure supporting",
            "package-types", "project-readiness", "project-tab"),
        new("source-analysis", "Source Analysis", ProjectEvidence, "snapshot source zip analyze fingerprint technology coverage source management analysis baseline version branch partly analyzed requires review snapshot registry",
            "technology-coverage", "source-management"),
        new("explorers", "Explorers and documents", ProjectEvidence, "specification constitution plan task data model explorer documents module", "task-explorer", "specification-review"),
        new("generated-documentation", "Generated documentation", ProjectEvidence, "autodoc generated docs explorer health freshness implementation-derived"),
        new("traceability", "Traceability", ProjectEvidence, "requirements traceability task alignment change traceability azure devops implementation evidence relationship review correlation suggested confirmed rejected decision reviewed requirement coverage mt-7 scenario association",
            "implementation-review", "relationship-review", "reviewed-coverage", "story-closure"),

        new("target-environment", "Target Environment", TestSetup, "environment tabs general project target application authentication endpoint browser thresholds core web vitals validation"),
        new("local-tester-trust", "Local Tester trust", TestSetup, "local tester trust trusted target environment local development dev qa test switch environment types loopback local tester mode production rc never configuration targetenvironments trusted active runs submission dry run"),
        new("connected-systems", "Connected Systems", TestSetup, "altinn system provider detect needs attention blocked review required manual automated readiness",
            "per-hop-authentication", "needs-attention", "detection-vs-configuration", "manual-vs-automated"),
        new("browser-authentication", "Browser authentication", TestSetup, "authentication attended unattended login mfa automation identity credential validate automated execution scheduled browser api credentials client credentials app role api key api area api areas not supported sign-in kind utdanning.write last run unattended login trace screenshots",
            "attended-login", "default-sign-in", "unattended-login", "api-credentials"),
        new("integrations", "Integration Catalog and IQR", TestSetup, "integration catalog iqr integration quality review proposal technical relationship consumer mapping contract owner who owns what connected systems altinn setup evidence",
            "setup-ownership"),
        new("test-data", "Test Data", TestSetup, "asset reporter child identity xml fixture payload scalar alias mapping fodselsnummer provenance built-in restore approve kode67",
            "test-data-page", "test-data-history", "reporter-vs-child", "asset-names", "xml-fixtures", "xml-field-mappings", "xml-provenance", "test-data-built-in"),
        new("schema-studio", "Schema Studio", TestSetup, "xsd schema validation contract generate xml snapshot"),
        new("setup-library", "Setup Library", TestSetup, "setup package export import preflight portable sanitized version"),

        new("testing", "Runtime testing", Testing, "runtime authentication proxy certificate edge frontend api quality review critical e2e"),
        new("browser-endpoint-discovery", "Browser and Endpoint Discovery", IntegrationE2E, "browser companion endpoint discovery observed dom accessibility performance traffic"),
        new("performance-test-review", "Performance Test Review", Testing, "performance load k6 scenario workload thresholds readiness run results compare history baseline dynamic parameter graphql verktøy verktoy automated testplans automatisert ytelse archived arkivert mixed rest graphql input object saved under json report",
            "performance-scenario", "dynamic-parameters", "step-ordering", "rest-graphql", "performance-readiness", "performance-results", "performance-compare-history", "performance-testplans"),
        new("quality-reviews", "Quality reviews", Testing, "infrastruktur infrastructure terraform qa adresser addresses per environment production not shown document quality review frontend api integration security fuzzing active tests fqr automated testplans automatisert verktøy verktoy universell utforming accessibility", "frontend-testplans", "integration-journeys", "infrastruktur"),
        new("klarhet", "Klarhet: Klar, Klar med begrensninger og Ikke klar", Testing, "klarhet readiness ready with limits klar med begrensninger ikke klar not ready sjekker checking verktøy verktoy tools pill card før du kjører before you run public only offentlige sider innlogging sign-in partial scope delvis omfang optional engines valgfrie motorer captured pages fangede sider stale snapshot sources changed component not included m2lb.common blocker run disabled"),
        new("aqr-real-calls", "API Quality Review: review real calls", Testing, "api quality review aqr review real calls run api quality review read-only requests executed logical issues source findings contracts introspection seen in real use counts endpoints groups sub-group show all noise wasm framework repeats captured calls saved calls save selected edit and resend run again compare differs same as saved delete all tag note request response search filter"),
        new("aqr-testplans", "API Quality Review: automated testplans", Testing, "api quality review aqr automated testplans testplan real calls request response run all verktøy verktoy tools rest graphql operation query get head run resend changes endringer expected answer forventet svar status inneholder show real values hidden refused passed failed not assessed seeded iterasjon 14 kode 6/7 skolenærvær hent på nytt kjør som run as person brukerid anti-disclosure samme svar som et barn som ikke finnes nonexistent gradert tilgang graded access m01 security classification saksbehandler case handler write back recorded",
            "kode67", "aqr-run-as", "aqr-anti-disclosure", "aqr-write-back"),
        new("aqr-review-checked", "API Quality Review: testplans checked by API review", Testing, "testplans checked by api review sjekkes av api review sjekk i api review review checks introspection policy nitro schema download sdl sign-in required us 52854 graphql eksponering exposure recorded passed failed partly checked archived arkivert testrapport api quality review aqr"),
        new("skolenaervaer", "Integration Quality Review: Skolenærvær", IntegrationE2E, "skolenaervaer skolenærvær testing integration quality review tab altinn mu mm bufdata rapportmottak utdanningsdata journey reporter child one click kjør alle tester dry run tørrkjøring default setup standardoppsett seed rydd opp cleanup lås testperiode period lock local m2lb tt02 history historikk sjekkes av integration review registrer i testplaner",
            "skolenaervaer-one-click", "skolenaervaer-history", "iqr-review-checked"),
        new("test-coverage-review", "Test Coverage & Overlap", Reviews, "test coverage overlap duplicate journeys qa scope"),
        new("code-risk-review", "Code Risk Review", Reviews, "code risk deterministic rules findings"),
        new("contract-testing", "API Quality Review: Contract checks", Testing, "contract checks contract testing aqr tab drift client schema no calls openapi swagger graphql schema version test revision assertion impact coverage archive retention"),
        new("integration-suites", "Integration Test Suites and multi-source E2E", IntegrationE2E, "integration suite composite source context multi-source end-to-end e2e stage altinn mu mm skolenaervaer bufdata subflow full e2e correlation readiness kode 6 7 schema namespace",
            "mu-mm-contract-risk"),
        new("suggested-e2e", "Suggested E2E tests and the Edge Companion", IntegrationE2E, "suggested tests critical e2e regression browser companion edge attended session pairing dom locator verification approve diagnostic flow route form razor search søk component radzen functional smoke manual test case expected result user action filter filtrer open result navigate test data placeholder alias approval ui test automation automate test plan testplan scenario test case planned in progress automated needs check mark automated create flow link flow archived deleted",
            "dom-verification", "companion-pairing", "automate-from-test-plan"),
        // 2026-12-14: Headless E2E — generated API tests for approved M2LB business flows in M2lbE2eTests; BirkNext calls no environment.
        new("headless-e2e", "Headless E2E", IntegrationE2E, "headless e2e api tester forretningsflyt flyter testflyt testflyter barneprofil b022-0059 m2lbe2etests generer og gjennomgå godkjenn og send gren branch pull request opprett pull request git credential manager gcm ingen pat lib birknext.e2e.runtime lock birknext.lock.json qa.json trx resultater blokkert rolle innlogging qa ikke tilgjengelig ikke dekket variabelgruppe e2e_test_password pipelines library testbruker01 oppsett forutsetninger aldri produksjon lagrede kall real calls foreslå flyt variabler sjekker utkast godkjent utdatert godkjenn flyt endre flyt test data seeded integrasjonsflyt integrasjon skolenærvær rapport altinn tt02 id-porten test innsender syntetisk barn merket for integrasjonsflyter endrer data denne flyten oppretter data stadier vent til følg tidsgrense antatt tidsavbrudd ikke nådd ikke observerbar nattlig idporten_test_client_id e2e_integration_child_pid neste steg sjekk oppsettet sjekk før sending forslag fra kode lag flyt for hånd manuell oppdater fra nyeste kall forventer nektet negativt oppslag b000-0000 kode 6 kode 7 maskert identiteter testbruker-begrenset e2e_test_password_testbruker_begrenset ikke implementert bufdata bekreftet indirekte reportmonth viewreport barnregistreringid pipelinen er opprettet historikk",
            "headless-e2e-flyt", "headless-e2e-flyter", "headless-e2e-send", "headless-e2e-resultatstatus", "headless-e2e-forutsetninger", "headless-e2e-integrasjon"),
        // 2026-12-14 (Testflyt): the step-by-step chapter for a tester who has never made a headless test; every Headless E2E tab and «Neste steg»
        // links into it (HeadlessE2ePresentation.GuideAnchors, checked by HeadlessE2eGuideLinkTests).
        new("headless-e2e-slik", "Slik lager du automatiserte headless-tester", IntegrationE2E, "slik lager du automatiserte headless tester testflyt testflyter testplan testtilfelle klar for generering klar med begrensninger ikke klar mangler api-expect testdata ikke koblet endrer data ikke støttet manuelt testtilfelle ny testflyt fra testplan lag testflyt dekker brukt i testflyt oppdater fra testtilfellet utdatert godkjenn for kjøring lag kopi tilbakestill til birknext-versjonen fra birknext felles fra testflyt resultat git clone git credential manager variabelgruppe library permit pipeline existing yaml branch policy bypass policies nattlig schedule testbruker01 testbruker-begrenset viewreport sjekk oppsettet i orden må rettes ukjent generer og vis endringer sjekk før sending godkjenn og send opprett pull request reviewer artifacts headless-e2e-trx velg trx-fil bestått feilet blokkert tidsavbrudd ikke nådd ikke observerbar ikke implementert feilsøking 401 403 readable false mfa ca låsefil birknext.lock.json flyt fjernet ikke 5xx forventet nektet felt fraværende var testdata identitet ordliste ikke overlapp utviklernes tester",
            "headless-e2e-innhold", "headless-e2e-hva", "headless-e2e-oppsett", "headless-e2e-git", "headless-e2e-oppsett-felt", "headless-e2e-sjekk-oppsett", "headless-e2e-azure",
            "headless-e2e-testbrukere", "headless-e2e-testflyt", "headless-e2e-endre", "headless-e2e-sjekker", "headless-e2e-godkjenn", "headless-e2e-generer", "headless-e2e-kjoring",
            "headless-e2e-resultater", "headless-e2e-feilsoking", "headless-e2e-felles", "headless-e2e-ordliste"),
        new("execution-results", "Test Execution & Evidence", Testing, "execution evidence results runs outcome passed failed not assessed partial run call attempt request response assertion graphql retry redacted export timeline traceability compare report retention journey performance parquet static assessment"),
        new("parquet-viewer", "Parquet Quality Review", Reviews, "parquet dataset data file bufdata validation rules profile compare baseline schema"),
        new("pipeline", "Pipeline Review", Reviews, "pipeline ci cd definitions needs refresh security scanning trivy msdo sast image scan push blocks nightly rescan placeholder verktøy testplans record sjekkes av pipeline review sikkerhetsskanning tests which tests run built but not run opt-in trx publish test results exit code 5 testprosjekt",
            "pipeline-review-test-runs", "pipeline-review-security", "pipeline-review-testplans"),
        // 2026-12-14: Infrastructure Review (Verktøy) — Terraform for QA/TT02 against the Target Environments; never production.
        new("infrastructure-review", "Infrastructure Review", Reviews, "infrastructure review infrastruktur terraform iac tfvars qa tt02 target environments adresser addresses matches differs missing helsesjekk health probe https tls offentlig tilgang public access managed identity key vault tilgang drift hemmeligheter secrets klartekst not stated in terraform infrastruktur røyktest i qa feature visibility verktøy aldri produksjon alerts varsler kql drift testmiljøer diagram",
            "infrastructure-review-tabs", "infrastructure-review-checks", "infrastructure-review-testplan"),
        // 2026-12-14: Gateway Review (Verktøy) — the reverse proxy / API gateway: routes from source, live checks, Proxy røyktest.
        new("gateway-review", "Gateway Review", Reviews, "gateway review proxy yarp reverse proxy api gateway m2lb proxy ruter routes policy innlogging anonym catch-all timeout health check cors korrelasjons-id correlation sikkerhetsheadere latency p95 røyktest proxy røyktest gateway røyktest api management apim nginx detected not reviewed feature visibility verktøy waf brannmur firewall policy environment filter check settings",
            "gateway-review-routes", "gateway-review-checks", "gateway-review-testplans"),
        new("robusthet", "Robusthet (Resilience)", Reviews, "robusthet resilience retry retries timeout tidsavbrudd circuit breaker kretsbryter backoff hedging dead-letter fallback polly http resilience standard resilience handler worst case verste ventetid treg nede slow down proxy gateway messaging wolverine verktøy",
            "robusthet-tabell", "robusthet-kjeder", "robusthet-funn"),
        // 2026-12-14: Messaging Review (asynchronous messaging; Norwegian guide entry).
        new("messaging", "Messaging Review", Reviews, "messaging meldinger asynkron wolverine service bus azure servicebus kø emne topic abonnement subscription dead letter feilkø dlq retry nytt forsøk outbox inbox idempotent duplikat stand-in røyktest meldinger røyktest håndterer handler terraform verktøy gateway review publish before commit sendt før lagring forbruker consumer abonnement uten forbruker diagram message flow",
            "messaging-review-handlers", "messaging-review-layout", "messaging-review-generic-checks", "messaging-review-checks", "messaging-review-testplans", "messaging-vs-gateway"),

        new("documentation-drift", "Documentation Drift", Governance, "drift compare changes overview authored generated lineage consistent difference conflict", "drift-statuses"),
        new("readiness", "Readiness and review decisions", Governance, "readiness blockers ownership next action review decision"),
        new("delivery-overview", "Delivery overview", Governance, "delivery overview virtual sdd backlog planned in progress implemented verified accepted blocked features user stories acceptance criteria"),
        new("delivery-reporting", "Delivery reporting", Governance, "delivery weekly report scrum master project leader stories features tasks progress baseline current snapshot export"),

        new("status-reference", "Status meanings", Reference, "status configured detected bound ready observed verified partial blocked needs review missing unavailable not applicable passed failed error not assessed cancelled timed out interrupted unknown outcome historical currently applicable",
            "configured-vs-detected", "observed-vs-verified", "execution-outcomes", "result-currency"),
        new("feature-availability", "Feature availability", Reference, "unavailable preview available azure not configured", "environment-analysis"),
        new("troubleshooting", "Troubleshooting", Reference, "problem fix missing empty blocked invalid tls baseline", "scenarios", "faq"),
        new("glossary", "Glossary", Reference, "terms definitions project package fixture contract baseline"),
        new("system-settings", "System Settings", VersionsWorkspace, "admin settings logging log levels debug trace retention live log unattended login trace diagnostics maintenance reset feature visibility hidden switch sidebar menu groups show diagnostic information copy diagnostics legacy optional runtime profile tester native developer container postgresql k6 environment",
            "runtime-profiles", "settings-overview", "feature-visibility", "settings-menu", "settings-logging"),
        new("versioning", "Versions: artifacts and BirkNext builds", VersionsWorkspace, "version versioning revision contract version test revision execution manifest historical pinned dependency build number commit ci application version release archive checksum companion version about",
            "artifact-versioning", "application-versioning"),
        new("whats-new", "What's new", VersionsWorkspace, "whats new release notes changes changelog version"),
        new("workspace-transfer", "Backup & Transfer", VersionsWorkspace, "backup restore export import package birknext move project integration disaster recovery passphrase encryption"),
        new("feature-matrix", "Feature matrix", Reference, "all features navigation purpose boundary", "where", "workflows"),
        new("discovery", "Navigation badges", Reference, "badge partial setup no evidence backend connectivity", "backend-connectivity", "validation"),
        new("ui-kit", "Shared UI components", Reference, "ui kit components buttons tags badges chips cards icons aksel designsystemet wcag contrast colours confirm dialog ui template tests style",
            "ui-kit-standards", "ui-kit-pages", "ui-kit-tests"),
        new("about", "About and limitations", Reference, "ecosystem optional extension limitations story behind birknext credits ajay anand claude ai-assisted development testers",
            "ecosystem", "optional-capabilities", "feature-details", "story"),
    ];

    /// <summary>The three audience areas of the Help Center. User guides are the default landing area.</summary>
    public enum GuideArea { UserGuides, Administration, TechnicalReference }

    public static string AreaLabel(GuideArea area) => area switch
    {
        GuideArea.Administration => "Administration", GuideArea.TechnicalReference => "Technical reference", _ => "User guides",
    };

    private static readonly HashSet<string> AdministrationTopics = new(StringComparer.Ordinal)
        { "target-environment", "local-tester-trust", "connected-systems", "browser-authentication", "integrations", "setup-library", "system-settings", "workspace-transfer" };
    private static readonly HashSet<string> ReferenceTopics = new(StringComparer.Ordinal)
        { "status-reference", "glossary", "feature-matrix", "discovery", "ui-kit", "about", "feature-availability" };

    public static GuideArea AreaOf(GuideTopic topic) =>
        AdministrationTopics.Contains(topic.Id) ? GuideArea.Administration : ReferenceTopics.Contains(topic.Id) ? GuideArea.TechnicalReference : GuideArea.UserGuides;

    /// <summary>
    /// When an article's content was last checked against the product, and which BirkNext version that was. Only articles that were actually
    /// verified are listed; every other article says its verification is not recorded (a modification date is never taken as verification).
    /// The evidence names what the check compared against (kept for reviewers; not shown as the guide itself).
    /// </summary>
    public sealed record ArticleVerification(string VerifiedOn, string AppliesTo, string Evidence);

    public static readonly IReadOnlyDictionary<string, ArticleVerification> Verified = new Dictionary<string, ArticleVerification>(StringComparer.Ordinal)
    {
        ["execution-results"] = new("2026-11-11", "BirkNext 1.0.0", "Execution Results areas and the Executed against panel; execution manifest acceptance AV-01–AV-33"),
        ["integration-suites"] = new("2026-11-11", "BirkNext 1.0.0", "Integration Test Suites headings; MU → MM gap report MM-G1"),
        ["suggested-e2e"] = new("2026-11-13", "BirkNext 1.0.0", "UI Test Automation → Suggested tests actions (functional discovery, manual test case, search → open a result, filters, Test Data at approval); Browser Companion pairing contracts"),
        ["versioning"] = new("2026-11-11", "BirkNext 1.0.0", "Artifact versioning acceptance AV-*; application versioning acceptance CI-*, RT-*, BV-*"),
        ["whats-new"] = new("2026-11-11", "BirkNext 1.0.0", "No release-notes source exists in this build"),
        ["status-reference"] = new("2026-11-11", "BirkNext 1.0.0", "ExecutionState and ResultApplicability contracts"),
        ["project-quality"] = new("2026-11-11", "BirkNext 1.0.0", "Project Dashboard and the workspace homes share DashboardPresentation.NextStep; ProjectQualityStages; ExecutionEvidenceFacts"),
        ["system-understanding"] = new("2026-11-11", "BirkNext 1.0.0", "SystemGuideService revisions (system_guide_revisions), SystemUnderstanding page, curated Skolenærvær draft"),
        ["troubleshooting"] = new("2026-11-11", "BirkNext 1.0.0", "Messages of the build-info card, Backup & Transfer import and Execution Results"),
        ["system-settings"] = new("2026-11-11", "BirkNext 1.0.0", "Application information card (api/system/build-info)"),
        ["workspace-transfer"] = new("2026-11-11", "BirkNext 1.0.0", "Backup & Transfer acceptance WT-01–WT-43"),
        ["manual-testing"] = new("2026-12-04", "BirkNext 1.0.0", "Protected plans (M03, M2LB Admin): 409 plan-permanent on archive/delete, kept by reset and re-import; rename, description, priority, estimate, Testdata (beskrivelse), Kommentarer, attachments (case + Testgjennomføring, Ctrl+V); Kildegrunnlag match/confirm and the approval guard; Norwegian originals never translated (browser journey on M2LB 98c4c23c; backend and frontend suites); 2026-12-04 sharing on save to the System Settings folder, the plan-file import, shared ordinary plans (read-only copies, import window, updates, Testoversikt tiles) and the per-kind reset options (backend and frontend tests); 2026-12-04 the Manuell / Teknisk testplan tag and the two Testplaner lists (TestPlanKindTests, SourceDrivenPlanningTests.SeededPlans)"),
        ["test-plan-suggestions"] = new("2026-11-18", "BirkNext 1.0.0", "Scenario ownership redesign: Manual / Technical / All / Needs attention views over one inventory, compact stepper and summary, preparation preview, specialist handoffs (browser acceptance on an M2LB-shaped synthetic project; 1440–390 px; isolated Release install)"),
    };

    private static readonly Dictionary<string, string[]> Related = new(StringComparer.Ordinal)
    {
        ["getting-started"] = ["source-analysis", "project-model", "recommended-workflow"],
        ["source-analysis"] = ["getting-started", "contract-testing", "documentation-drift"],
        ["target-environment"] = ["browser-authentication", "connected-systems", "test-data"],
        ["local-tester-trust"] = ["target-environment", "aqr-testplans", "skolenaervaer"],
        ["aqr-real-calls"] = ["browser-endpoint-discovery", "aqr-testplans", "quality-reviews"],
        ["aqr-testplans"] = ["aqr-real-calls", "aqr-review-checked", "browser-endpoint-discovery"],
        ["aqr-review-checked"] = ["aqr-real-calls", "aqr-testplans", "technical-testing"],
        ["connected-systems"] = ["target-environment", "integration-suites", "integrations"],
        ["contract-testing"] = ["test-data", "execution-results", "versioning"],
        ["integration-suites"] = ["contract-testing", "connected-systems", "execution-results"],
        ["suggested-e2e"] = ["browser-authentication", "browser-endpoint-discovery", "execution-results"],
        ["execution-results"] = ["status-reference", "versioning", "troubleshooting"],
        ["versioning"] = ["execution-results", "system-settings", "workspace-transfer"],
        ["workspace-transfer"] = ["versioning", "system-settings", "connected-systems"],
        ["test-data"] = ["contract-testing", "schema-studio", "suggested-e2e"],
        ["status-reference"] = ["glossary", "troubleshooting", "execution-results"],
        ["troubleshooting"] = ["status-reference", "glossary", "feature-availability"],
        ["system-settings"] = ["versioning", "workspace-transfer", "feature-availability"],
    };

    /// <summary>Related guides of a topic (explicit, reviewed list; empty when none is defined).</summary>
    public static IReadOnlyList<GuideTopic> RelatedTo(string topicId) =>
        Related.TryGetValue(topicId, out var ids) ? [.. ids.Select(id => Topics.FirstOrDefault(t => t.Id == id)).OfType<GuideTopic>()] : [];

    /// <summary>One line per category for the Help Center home (what the group helps with), and its icon key.</summary>
    public static readonly IReadOnlyDictionary<string, (string Icon, string Description)> GroupInfo = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        [HowTo] = ("flow", "Testerreiser steg for steg: manuell og teknisk testing og alle typer testplaner, fra import til eksport, med ekte testdata."),
        [GettingStarted] = ("start", "What BirkNext does and the first steps with a project."),
        [ProjectEvidence] = ("source", "Projects, source snapshots, documents and traceability."),
        [TestSetup] = ("setup", "Target environments, connected systems, integrations and Test Data."),
        [Testing] = ("test", "Reviews, contract and performance tests, results and evidence."),
        [IntegrationE2E] = ("flow", "Integration suites, Skolenærvær and end-to-end browser tests."),
        [Governance] = ("review", "Readiness, review decisions, drift and delivery reporting."),
        [VersionsWorkspace] = ("box", "Versions, settings, backup and what changed."),
        [Reference] = ("book", "Status meanings, glossary, troubleshooting and feature reference."),
    };

    /// <summary>The getting-started journey of a new tester: ten steps, each one an existing article (never one giant article).</summary>
    public static readonly IReadOnlyList<(string Title, string TopicId)> Journey =
    [
        ("What BirkNext does", "overview"), ("Import a source project", "getting-started"), ("Select the project and snapshot", "project-model"),
        ("Understand the system", "system-understanding"), ("Review requirements", "traceability"), ("Inspect integrations", "integrations"),
        ("Prepare Test Data", "test-data"), ("Prepare an Integration Suite", "integration-suites"), ("Check execution readiness", "readiness"),
        ("Review execution evidence", "execution-results"),
    ];

    /// <summary>The topic before and after a topic in reading order (the registry order), for article paging.</summary>
    public static (GuideTopic? Previous, GuideTopic? Next) Neighbours(string topicId)
    {
        for (var i = 0; i < Topics.Count; i++)
            if (Topics[i].Id == topicId) return (i > 0 ? Topics[i - 1] : null, i < Topics.Count - 1 ? Topics[i + 1] : null);
        return (null, null);
    }

    public static GuideTopic? TopicFor(string? anchor) =>
        string.IsNullOrWhiteSpace(anchor) ? null : Topics.FirstOrDefault(t => t.Owns(anchor.TrimStart('#')));

    /// <summary>Search over titles, groups, keywords, headings and body text (see <see cref="UserGuideSearch"/>). An empty query returns nothing.</summary>
    public static IReadOnlyList<GuideTopic> Search(string? query) => [.. UserGuideSearch.Find(query).Select(h => h.Topic)];

    public static readonly IReadOnlyList<GuideTaskCard> TaskCards =
    [
        new("Test manually, step by step", "Every manual journey from import to the Azure DevOps export, with real QA test data.",
            "When you are new to Manual Testing, or unsure what comes next.", "/manual-testing", "Open Manual Testing", "how-to-manual-test"),
        new("Test technically, step by step", "Every technical journey and every tool, with API sign-in kinds and real examples.",
            "When you are new to Technical Testing or a tool.", "/technical-testing", "Open Technical Testing", "how-to-technical-test"),
        new("Run an automated testplan", "What to prepare, how to run and what to check after, for every testplan BirkNext brings.",
            "Before you run a seeded testplan such as US 52881 or Kode 6/7.", "/technical-testing/plans", "Open Testplaner", "how-to-testplans"),
        new("Import a project", "Bring a project ZIP into BirkNext: documents become artifacts, source becomes a Source Analysis snapshot.",
            "First time, or when a new version or another package (docs, contracts, infrastructure) is available.", "/project-import", "Open Prosjektkilder", "getting-started"),
        new("Configure Project", "Tell BirkNext which logical system an environment tests and which imported packages provide its evidence.",
            "After importing, when the next step on Project Dashboard suggests it, or when evidence comes from several packages.", TargetEnvironmentTab("project"), "Open Project", "project-model"),
        new("Set up Target Environment", "Configure the deployed system under test: URL, authentication, discovery, thresholds.",
            "Before any runtime review: frontend, API, integration, performance or end-to-end testing.", "/admin/system-settings?section=target-environments", "Open Target Environments", "target-environment"),
        new("Review Connected Systems", "See what a connected system such as Altinn needs before manual or automated testing, and fix it in priority order.",
            "When a test pack depends on an external system, or Needs attention lists blockers.", TargetEnvironmentTab("external"), "Open Connected Systems", "connected-systems"),
        new("Prepare Test Data", "Register and approve reusable assets — identities, values and XML fixtures — that tests reference by alias.",
            "When readiness reports missing or unapproved Test Data, or a new XML fixture is needed.", "/test-data", "Open Test Data", "test-data"),
        new("Build a performance scenario", "Turn discovered operations into executable steps with runtime values, then check readiness and run.",
            "When an API needs a controlled load test with thresholds and a baseline.", "/performance-test-review", "Open Performance Test Review", "performance-test-review"),
        new("Review Documentation Drift", "Compare authored intent with generated documentation and follow changes across imports of the same project.",
            "After importing a project that has generated documentation, or a new revision of it.", "/documentation-drift", "Open Documentation Drift", "documentation-drift"),
    ];

    /// <summary>The canonical status vocabulary. Wording follows the product UI.</summary>
    public static readonly IReadOnlyList<GuideStatusTerm> StatusTerms =
    [
        new("Configured", "info", "Saved, authoritative configuration — a value you or an approved setup stored.", "Not proof that the value works; verification is separate."),
        new("Detected", "neutral", "A value BirkNext found (source, metadata, Test Pack, observation) and proposes. It is not saved until you apply it.", "Configured. Detection never overwrites an explicit saved value."),
        new("Bound", "info", "A reference to known evidence, such as an imported package bound to a Project role.", "Ready. A bound package can still lack the capability the role needs."),
        new("Ready", "ready", "Every requirement for that one dimension is met.", "Passed or verified. Ready for manual testing is not ready for automated execution."),
        new("Observed", "info", "Runtime or browser evidence exists — for example a sign-in seen in Browser Discovery.", "Verified. Observed evidence has not been checked against verification criteria."),
        new("Verified", "ready", "The evidence satisfied explicit verification criteria.", "Observed or configured."),
        new("Partial", "partial", "Some, but not all, of what the dimension needs is present.", "Failed. Partial evidence is usable where it is complete."),
        new("Blocked", "critical", "Something required is missing, so this activity cannot proceed.", "Review required, which never stops preparation on its own."),
        new("Needs review / Review required", "warning", "A person must look at it: a proposal, a conflict, incomplete evidence or a change.", "Blocked. Review items do not stop manual preparation."),
        new("Missing", "critical", "Required input does not exist yet.", "Not applicable, and not \"no evidence of a problem\"."),
        new("Not configured", "neutral", "The feature or setting works, but nobody has configured it for this environment.", "Unavailable."),
        new("Unknown", "not-assessed", "BirkNext has no configured or reviewed answer — it does not guess.", "Not required."),
        new("Not required", "neutral", "Explicitly configured as not needed.", "Unknown."),
        new("Not verified", "not-assessed", "No verification has been recorded yet.", "Failed verification."),
        new("Unavailable", "neutral", "The BirkNext capability itself is not ready for normal use.", "Not configured. Configuration alone does not make it available."),
        new("Not applicable (N/A)", "neutral", "The review or check does not fit this project.", "Unsupported, which is a tool limitation for something that does apply."),
    ];

    /// <summary>Execution outcomes of a run or a call (Test Execution &amp; Evidence). They describe what happened at runtime, never review readiness.</summary>
    public static readonly IReadOnlyList<GuideStatusTerm> ExecutionOutcomes =
    [
        new("Passed", "ready", "The call was sent, a response was received and every assertion held.", "HTTP 200 alone: a 200 with failed assertions or GraphQL errors is not Passed."),
        new("Failed", "critical", "A response was received and at least one assertion did not hold.", "Error: Failed means the target answered differently from what the test expects."),
        new("Error", "critical", "The call could not complete (connection, TLS, protocol or contract-check error).", "Failed: an Error says nothing about the target's business behaviour."),
        new("Timed out", "critical", "No complete response arrived within the call's time limit.", "Unknown outcome is not safe to retry: a data-changing call may have taken effect."),
        new("Blocked", "warning", "Refused before sending (safety policy, missing confirmation for a data-changing call, authentication unavailable, a dependency that did not pass).", "Failed: nothing was sent, so nothing about the target is known."),
        new("Not assessed", "not-assessed", "Sent and answered, but there was nothing to judge (no assertion, or an assertion that could not be evaluated, such as a response without a documented schema).", "Passed: no assertion is not a success."),
        new("Skipped", "neutral", "Not sent because the run stops at the first failure.", "Blocked: skipping is a run choice, not a refusal."),
        new("Cancelled", "neutral", "Stopped by a person while running.", "Failed or Error."),
        new("Interrupted", "warning", "BirkNext stopped while the call was running or before it started; the outcome of a running call is unknown and it was not sent again.", "Failed: an unknown outcome must be checked at the target before retrying."),
    ];

    /// <summary>Whether a stored result is still evidence for what is current (the Executed against panel). The result itself never changes.</summary>
    public static readonly IReadOnlyList<GuideStatusTerm> ResultCurrency =
    [
        new("Current definitions", "ready", "Every definition the run used is still the current one, unchanged, and BirkNext materialised the calls from them.", "A newer result: this says the old result still applies, not that it was re-run."),
        new("Historical result", "warning", "At least one definition (contract, test revision, Test Data, endpoint binding, suite) has changed since the run. The result stays true for what it ran against.", "Failed: a historical PASS is still a PASS for the version it tested."),
        new("Currency unknown", "not-assessed", "The run has no execution manifest (created before manifests existed) or names references BirkNext cannot verify (a hand-built run or an override).", "Historical or current: neither can be claimed."),
    ];

    public static readonly IReadOnlyList<GuideGlossaryEntry> Glossary =
    [
        new("Project", "The logical system under test, configured per Target Environment. It binds evidence from one or more imported packages; it is not \"the latest ZIP\"."),
        new("Package", "One imported archive (Prosjektkilder or Source Analysis upload). An independent evidence provider: source and docs, source only, docs only, contracts, infrastructure or shared source."),
        new("Source snapshot", "An immutable, fingerprinted Source Analysis record of one archive. New analysis creates a new snapshot; history is never rewritten."),
        new("Evidence", "Anything BirkNext can show for a claim: documents, source declarations, configuration, observations, test executions."),
        new("Binding", "A saved reference from a Project role (or consumer) to specific evidence. Changing a binding never deletes the import or snapshot."),
        new("Test Pack", "A built-in description of what a domain test (for example Skolenærvær report intake) needs: evidence roles, systems, Test Data roles."),
        new("Artifact Pack", "A group of project documents inside a repository (for example one Spec-Kit feature folder). Reviews read one pack and its shared artifacts."),
        new("Test Data asset", "A reusable, centrally owned value, identity, payload or file with an alias, a status and a scope. Consumers reference it; they never copy it."),
        new("Fixture", "An approved Test Data payload used by a test — for example an XML report validated against its XSD."),
        new("Contract", "A declared interface: OpenAPI, GraphQL schema, XSD or message contract, kept with its source provenance."),
        new("Runtime evidence", "What was observed or executed against a deployed target, as opposed to what source or configuration declares."),
        new("Observed", "Runtime evidence exists. Not the same as verified."),
        new("Verified", "Evidence satisfied explicit verification criteria."),
        new("Baseline", "A performance run you explicitly promote for comparison. The newest run never becomes the baseline automatically."),
        new("Fingerprint", "A content hash identifying an exact file, archive or revision."),
        new("Applicability", "Whether a review fits the project. Not applicable is not a failure; Unsupported is a tool limitation."),
        new("Execution manifest", "The record of exactly what one test run executed against: contract version, test revision, Test Data version, endpoint binding, suite revision, environment and BirkNext build. Written once with the run and never changed."),
        new("Historical result", "A result whose pinned definitions have since changed. It stays true for what it ran against; it is not evidence for the current definitions."),
        new("Composite source context", "The approved mapping of an end-to-end flow's stages to imported source snapshots (for example Altinn, MU, MM, Skolenærvær, Bufdata), possibly from different projects."),
        new("Attended session", "A browser session in which a person is present and signed in; the Edge Companion acts only in that session and never stores credentials."),
        new("Build version", "Which build of BirkNext itself is running: application version plus channel (Local, CI build, Release) and, for CI, the pipeline run. Not the version of the application you test."),
    ];

    public static readonly IReadOnlyList<GuideTroubleshootingEntry> Troubleshooting =
    [
        new("«This package is older than the BirkNext that last used your data» (or «The database requires a newer BirkNext»)",
            "The package you started is older than the BirkNext you used before: a later version has already updated your data. Your data is not changed.",
            "Download BirkNext-Tester-Windows-x64 from the most recent pipeline run and install it with Update-BirkNext.exe (it refuses older packages), or start the BirkNext you used before.",
            Href("tester-package"), "Open Start BirkNext on Windows"),
        new("Project documents are missing in the Explorers", "The documentation package is not bound to the Project, or a role has several candidates and needs a selection.",
            "Bind the documentation role on the Project tab, or choose the artifact in the Explorer.", TargetEnvironmentTab("project"), "Open Project"),
        new("Source Analysis has no snapshot", "Only documents were imported, or the source upload failed.",
            "Import the source package or upload it in Source Analysis. A docs-only project is still valid for document reviews.", "/source-analysis", "Open Source Analysis"),
        new("An Explorer is empty", "No artifact of that role was detected in any bound package. Every role is optional.",
            "Import or bind the package that holds the document, or import the single document in the Explorer.", "/specification-explorer", "Open Specification Explorer"),
        new("Contract source is ambiguous", "Several snapshots or XSD files match, and BirkNext never picks the newest by date.",
            "Choose the snapshot and XSD explicitly, or bind the contract package on the Project tab.", "/schema-studio", "Open Schema Studio"),
        new("Test Data is incomplete", "A required role (reporter, child, XML fixture) has no approved asset.",
            "Register or approve the asset in Test Data; the consumer then references it by alias.", "/test-data", "Open Test Data"),
        new("XML fixture is invalid", "The fixture does not validate against the selected XSD, or a mapping points to a path the XSD no longer has.",
            "Regenerate from the current XSD, review changed mappings, then validate again.", "/test-data", "Open Test Data"),
        new("A Connected System is blocked", "Needs attention lists a blocker: missing execution credentials, missing Test Data, or execution safety not met.",
            "Fix blockers first, in the order shown; review items can wait.", TargetEnvironmentTab("external"), "Open Connected Systems"),
        new("Browser authentication is not observed", "No sign-in from this app was captured by Browser Discovery yet.",
            "Sign in to the app with the Browser Companion running. Observed sign-in is still not verification.", TargetEnvironmentTab("browser"), "Open Browser Discovery"),
        new("Unattended login: credential missing", "No login name and password are stored for the automation identity, or the stored credential cannot be read on this backend.",
            "Edit the unattended login and enter both the login name and the password, then validate.", "/admin/system-settings?section=target-environments&tab=auth", "Open Authentication"),
        new("Unattended login: authentication rejected", "The login page refused the login name or password. BirkNext does not retry it, so the account is not locked.",
            "Check the credential of the automation identity, save it again and validate once.", "/admin/system-settings?section=target-environments&tab=auth", "Open Authentication"),
        new("Unattended login: MFA detected", "The identity met an MFA, one-time code or conditional access challenge. Unattended login never answers it.",
            "Use attended login for this identity, or configure an automation identity that does not require MFA.", "/admin/system-settings?section=target-environments&tab=auth", "Open Authentication"),
        new("Unattended login: target unavailable or success marker not found", "The login URL did not answer, or the URL text/marker that confirms a successful login did not appear.",
            "Check the login target and the success detection, then validate again.", "/admin/system-settings?section=target-environments&tab=auth", "Open Authentication"),
        new("Unattended login: browser engine unavailable", "The automation browser could not start on this backend.",
            "Check the browser engine in Frontend Testing Capabilities.", "/admin/system-settings?section=frontend-quality-engines", "Open Frontend Testing Capabilities"),
        new("Performance readiness is blocked", "Target not reachable, TLS not trusted, a step lacks a runtime value, authentication or execution safety is missing.",
            "Open the Readiness tab and resolve the listed checks. Readiness never runs a load test.", "/performance-test-review?tab=readiness", "Open Performance Test Review"),
        new("TLS trust is missing", "The target uses a certificate the test container does not trust.",
            "Trust the certificate authority in the machine-local store shown in Performance Test Engines.", "/admin/system-settings?section=performance-test-engines&focus=container-tls-trust", "Open Performance Test Engines"),
        new("No baseline for comparison", "No run has been promoted to baseline yet.",
            "Promote a completed, comparable run to baseline in History. The latest run is never promoted automatically.", "/performance-test-review?tab=history", "Open Performance Test Review"),
        new("Build provenance is missing or Unknown build", "The build was made without the build-identity step (a CI run that skipped it, or a component built without the version targets), or the commit cannot be read.",
            "Open System Settings → General → Application information and the technical details. Use a package produced by the pipeline; a local build always says Local build and is never a release.", "/admin/system-settings", "Open System Settings"),
        new("Frontend and backend are different builds", "The browser loaded a frontend from another build than the backend it talks to (an old tab, a cached frontend or two packages mixed).",
            "Reload the page; if it persists, start the frontend and backend from the same package. Application information shows both builds.", "/admin/system-settings", "Open System Settings"),
        new("A result is labelled Historical", "A contract, test revision, Test Data version, endpoint binding or suite revision the run used has changed since. The result is still true for what it ran against.",
            "Open the run's Executed against panel to see which dependency moved, then run the current definitions to get a current result.", "/execution-results", "Open Test Execution & Evidence"),
        new("An import reports conflicts or needs revalidation", "The package holds objects that already exist with other content, or environment-bound objects that need a destination environment.",
            "Review each conflict in Backup & Transfer → Import, choose an environment explicitly, then revalidate the imported (disabled) systems and flows before using them.", "/workspace-transfer", "Open Backup & Transfer"),
        new("BirkNext (Tester Package) says the package is incomplete or damaged", "The ZIP was not fully extracted: it was opened without Extract All, the download was cut short, or the extract folder path was too long and Windows left deep files out.",
            "Download the Tester Package again, use Extract All into a short folder such as C:\\BirkNext, and start Start-BirkNext.exe from there.", Href("tester-package"), "Read: Start BirkNext on Windows"),
        new("BirkNext (Tester Package) cannot write to its data folder", "Your Windows user may not write to the data folder (a read-only, managed or synchronised location).",
            "Make sure you can write to %LOCALAPPDATA%\\BirkNext, or start with another folder: Start-BirkNext.exe --data-dir <full path>.", Href("tester-package"), "Read: Start BirkNext on Windows"),
        new("The browser asks for a connection code", "This browser was not opened by BirkNext, the link was opened more than two minutes after start, or BirkNext was restarted.",
            "Enter the code shown in the BirkNext start window. A link that opens BirkNext works once; the code works in any browser on this PC.", Href("tester-package"), "Read: Start BirkNext on Windows"),
        new("Start-BirkNext.exe says BirkNext is already running", "BirkNext is already running for this Windows user (perhaps in another window).",
            "Use the open BirkNext window (or the browser it opened). Close that window first if you want to restart BirkNext.", Href("tester-package"), "Read: Start BirkNext on Windows"),
        new("The first start of the Tester Package takes long", "The first start creates the local database and prepares the application; antivirus scanning can add time.",
            "Wait while the window still reports progress. If it stops with a message, follow it; Start-BirkNext.exe --diagnostics collects details without passwords.", Href("tester-package"), "Read: Start BirkNext on Windows"),
        new("Generated documentation is unavailable", "The imported project has no generated documentation folders, or they were not captured.",
            "Generated documentation is optional. Re-import a package that contains it if you need Health or Drift.", "/generated-documentation-health", "Open Generated Documentation Health"),
    ];
}
