using System.Security.Cryptography;
using System.Text;

namespace BirkNext.TestEvidence;

/// <summary>
/// Developer Test Coverage Review engine (2026-12-02): turns the snapshot's developer-test inventory into review groups with rule-generated
/// questions. Pure and deterministic (the same inventory, catalog and rule version give the same groups in the same order); no I/O, no AI, nothing
/// executed. Groups follow the source's own ownership — module → test project → test class — and never invent business names. Every question
/// names its rule, the evidence that triggered it and what it does NOT establish.
/// </summary>
public static class DeveloperTestReviewEngine
{
    public const int RuleVersion = 2; // 2: DEV-016 GraphQL exposure tested without the service host (2026-12-09)
    public const string GroupPrefix = "dtr1";

    /// <summary>Folders that hold code of every module and are therefore never a module themselves.</summary>
    private static readonly HashSet<string> GenericRoots = new(StringComparer.OrdinalIgnoreCase) { "src", "source", "test", "tests", "app", "apps", "code" };

    /// <summary>The module a test belongs to: the archive's top folder (M2LB: «HendelseService/tests/…» → HendelseService); a generic top folder
    /// («tests/…») gives the test project instead. Never a guess from a name.</summary>
    public static string ModuleOf(string filePath, string project)
    {
        var parts = filePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && !GenericRoots.Contains(parts[0]) ? parts[0] : project;
    }

    /// <summary>The group a test belongs to: its outermost test class (nested classes stay with it) in its project and module.</summary>
    public static (string Key, string OuterClass) GroupKeyOf(SourceTestDefinition t)
    {
        var outer = t.ClassName.Split('+')[0];
        return ($"{ModuleOf(t.FilePath, t.Project)}|{t.Project}|{outer}", outer);
    }

    public static string GroupIdOf(string key) => $"{GroupPrefix}-{Hash(key)[..16]}";

    /// <param name="requirements">The project's specification catalog (requirement id, specification path), or null when there is none.</param>
    public static DevReviewModel Build(SourceTestInventory inventory, IReadOnlyList<(string RequirementId, string Path, string Title)>? requirements = null)
    {
        var tests = inventory.Definitions;
        var evidenceMissing = tests.Count > 0 && tests.All(t => t.Verification is null);
        var groups = new List<DevReviewGroup>();
        var ruleHits = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var g in tests.GroupBy(t => GroupKeyOf(t).Key, StringComparer.Ordinal))
        {
            var members = g.OrderBy(t => t.FilePath, StringComparer.Ordinal).ThenBy(t => t.Line).ThenBy(t => t.StableIdentity, StringComparer.Ordinal).ToList();
            var first = members[0];
            var module = ModuleOf(first.FilePath, first.Project);
            var outer = GroupKeyOf(first).OuterClass;
            var review = members.Select(t => ToReviewTest(t, module, requirements)).ToList();
            var group = Group(g.Key, module, first.Project, outer, review, members, requirements);
            foreach (var q in group.Questions) ruleHits[q.Rule] = ruleHits.GetValueOrDefault(q.Rule) + 1;
            groups.Add(group);
        }
        groups = [.. groups.OrderBy(x => x.Module, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Priority).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.GroupId, StringComparer.Ordinal)];
        var modules = groups.GroupBy(x => x.Module, StringComparer.OrdinalIgnoreCase)
            .Select(m => new DevReviewModule(m.Key, m.Count(), m.Sum(x => x.Tests), m.Count(x => x.Priority == DevReviewPriority.High), m.Count(x => x.Priority == DevReviewPriority.Medium))
            { Tracks = m.GroupBy(x => x.Track).ToDictionary(t => t.Key.ToString(), t => t.Count()) }).ToList();
        var limitations = new List<string>
        {
            "Bevis er lest fra kildekoden (syntaks), ikke fra kjøringer: at en test finnes, betyr ikke at den har kjørt eller bestått.",
            "En gjenkjent kontroll viser at testen sjekker noe; den viser ikke at forretningsresultatet er verifisert.",
            "Manglende kobling til et krav betyr «tilknytning ikke bekreftet», aldri at kravet er utestet.",
        };
        if (evidenceMissing) limitations.Insert(0, "Testene ble lest før utviklertestgjennomgangen fantes: grupper vises, men kontroller og testdobler er ukjente. Analyser kilden på nytt (importer prosjektet igjen).");
        if (requirements is null) limitations.Add("Prosjektet har ingen spesifikasjonskatalog på serveren: krav-id-er i testene kan ikke kvalifiseres.");
        return new DevReviewModel
        {
            SnapshotId = inventory.SnapshotId, SnapshotFingerprint = inventory.SnapshotFingerprint, RuleVersion = RuleVersion, Declarations = tests.Count,
            Analyzed = tests.Count(t => t.Verification is not null), EvidenceMissing = evidenceMissing, Modules = modules, Groups = groups,
            RuleHits = new Dictionary<string, int>(ruleHits, StringComparer.Ordinal), UnsupportedLibraries = UnsupportedLibraries(inventory), Limitations = limitations,
        };
    }

    private static DevReviewTest ToReviewTest(SourceTestDefinition t, string module, IReadOnlyList<(string RequirementId, string Path, string Title)>? requirements)
    {
        var v = t.Verification;
        var links = t.References.Where(r => r.Kind == TestReferenceKind.Requirement).GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .Select(r => Resolve(r.OrderBy(x => x.Confidence).First(), module, requirements)).OrderBy(l => l.RequirementId, StringComparer.Ordinal).ToList();
        return new DevReviewTest(t.TestDefinitionId, t.MethodName, t.ClassName, t.FilePath, t.Line, t.Kind.ToString(), t.InlineDataRows, t.HasDynamicData,
            v?.Checks ?? [], v?.Doubles ?? [], v?.DeclaredEndToEnd, links, v is not null, t.SourceFingerprint);
    }

    /// <summary>A requirement id is resolved only within the test's own module: one specification there = confirmed; several = ambiguous (all
    /// listed, none chosen); none = not in the module. A mention in a comment or a string stays a mention. Never across modules.</summary>
    public static DevRequirementLink Resolve(SourceTestReference reference, string module, IReadOnlyList<(string RequirementId, string Path, string Title)>? requirements)
    {
        var id = reference.Id.Trim();
        if (requirements is null) return new(id, DevLinkState.Mentioned, [], $"{reference.Basis}; ingen spesifikasjonskatalog å kvalifisere mot");
        var specs = requirements.Where(r => string.Equals(r.RequirementId, id, StringComparison.OrdinalIgnoreCase)
                && r.Path.Replace('\\', '/').StartsWith(module + "/", StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Path).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToList();
        if (reference.Confidence is TestEvidenceConfidence.Inferred or TestEvidenceConfidence.Unresolved)
            return new(id, DevLinkState.Mentioned, specs, $"{reference.Basis} — en omtale, ikke en kobling");
        return specs.Count switch
        {
            1 => new(id, DevLinkState.Confirmed, specs, $"{reference.Basis}; definert i én spesifikasjon i modulen {module}"),
            0 => new(id, DevLinkState.NotInModule, [], $"{reference.Basis}; ingen spesifikasjon i modulen {module} definerer {id}"),
            _ => new(id, DevLinkState.Ambiguous, specs, $"{reference.Basis}; {specs.Count} spesifikasjoner i modulen {module} definerer {id} — ingen er valgt"),
        };
    }

    private static DevReviewGroup Group(string key, string module, string project, string outerClass, List<DevReviewTest> tests, List<SourceTestDefinition> source,
        IReadOnlyList<(string RequirementId, string Path, string Title)>? requirements = null)
    {
        var shortName = outerClass.Contains('.') ? outerClass[(outerClass.LastIndexOf('.') + 1)..] : outerClass;
        var display = DisplayNameOf(tests[0].FilePath, project, shortName);
        var questions = new List<DevReviewQuestion>();
        string Ref(DevReviewTest t, int line) => $"{t.Method} ({t.FilePath}:{line})";
        static bool Real(DevRecognizedCheck c) => c.Kind is not (DevCheckKind.Trivial or DevCheckKind.Custom);
        var analyzed = tests.Where(t => t.Analyzed).ToList();
        var doubles = tests.SelectMany(t => t.Doubles.Select(d => (t, d))).ToList();
        var classScoped = doubles.Any(x => x.d.Scope == DevEvidenceScope.Class);
        var scopeNote = classScoped ? " Funnet i klassen (felter, konstruktør eller hjelpemetoder): om hver enkelt test bruker den, er ikke bekreftet." : "";

        // DEV-003 / DEV-012: requirement relationships, never a coverage claim.
        var confirmed = tests.SelectMany(t => t.Requirements.Where(r => r.State == DevLinkState.Confirmed).Select(r => (t, r))).ToList();
        if (confirmed.Count > 0)
            questions.Add(new("DEV-003", RuleVersion, $"Krav bekreftet i modulens spesifikasjon: {string.Join(", ", confirmed.Select(x => x.r.RequirementId).Distinct().Order())}.",
                "Testen navngir kravet, og nøyaktig én spesifikasjon i samme modul definerer det.", [.. confirmed.Take(8).Select(x => $"{x.r.RequirementId} → {x.r.Specifications[0]} ({x.t.Method})")],
                "En kobling sier hva testen gjelder, ikke hvor mye av kravet den dekker.", IsQuestion: false));
        var unconfirmed = tests.SelectMany(t => t.Requirements.Where(r => r.State != DevLinkState.Confirmed).Select(r => (t, r))).ToList();
        if (confirmed.Count == 0)
            questions.Add(new("DEV-012", RuleVersion, "Tilknytning til krav ikke bekreftet.",
                unconfirmed.Count == 0 ? "Ingen test i gruppen navngir et krav." : "Testene nevner krav-id-er som ikke kan kvalifiseres i modulens spesifikasjoner.",
                [.. unconfirmed.Take(8).Select(x => $"{x.r.RequirementId}: {x.r.State} ({x.t.Method})")],
                "Det betyr ikke at noe krav er utestet.", IsQuestion: false));

        // DEV-004: a test double replaces a real dependency.
        var replaced = doubles.Where(x => x.d.Kind is DevDoubleKind.Substitute or DevDoubleKind.MockObject or DevDoubleKind.Fake or DevDoubleKind.HttpStub).ToList();
        if (replaced.Count > 0)
            questions.Add(new("DEV-004", RuleVersion, "Er integrasjonen mot den faktiske avhengigheten verifisert andre steder?",
                $"Testene erstatter {Names(replaced.Select(x => x.d.Target ?? x.d.Library))} med testdobler ({Names(replaced.Select(x => x.d.Library))}).",
                [.. replaced.DistinctBy(x => (x.d.Target, x.d.Rule, x.d.Scope)).Take(8).Select(x => $"{x.d.Library} {x.d.Target ?? ""} — {(x.d.Scope == DevEvidenceScope.Class ? "klassen" : x.t.Method)}, linje {x.d.Line}")],
                "En testdobbel viser hva testen IKKE kjører mot; om den virkelige avhengigheten er testet et annet sted, er ukjent." + scopeNote));

        // DEV-005: a UI component rendered with controlled services.
        if (doubles.Any(x => x.d.Kind == DevDoubleKind.ComponentHost) && replaced.Count > 0)
            questions.Add(new("DEV-005", RuleVersion, "Er den sammenhengende arbeidsflyten verifisert i et integrert testmiljø?",
                "Komponenten rendres i bUnit med kontrollerte tjenester i stedet for de virkelige.", [.. doubles.Where(x => x.d.Kind == DevDoubleKind.ComponentHost).Take(1).Select(x => $"{x.d.Library} ({x.t.FilePath}:{x.d.Line})")],
                "Komponenttesten viser oppførselen til komponenten, ikke hele flyten med backend og tilgangsstyring."));

        // DEV-006: only an HTTP status is checked.
        var statusOnly = analyzed.Where(t => t.Checks.Any(c => c.Kind == DevCheckKind.HttpStatus) && t.Checks.Where(Real).All(c => c.Kind is DevCheckKind.HttpStatus or DevCheckKind.Authorization)).ToList();
        if (statusOnly.Count > 0)
            questions.Add(new("DEV-006", RuleVersion, "Er det nødvendig å kontrollere forretningsresultatet etter API-kallet?",
                $"{statusOnly.Count} test(er) kontrollerer HTTP-status uten en gjenkjent kontroll av resultatet etterpå.",
                [.. statusOnly.Take(8).Select(t => Ref(t, t.Checks.First(c => c.Kind == DevCheckKind.HttpStatus).Line))],
                "Ingen støttet kontroll av resultatet er gjenkjent — det betyr ikke at testen mangler den (en egen hjelpemetode kan gjøre det)."));

        // DEV-007: recognised messaging or storage evidence (what the tests technically reach).
        var boundary = analyzed.SelectMany(t => t.Checks.Where(c => c.Kind is DevCheckKind.Storage or DevCheckKind.Messaging or DevCheckKind.GraphQl).Select(c => (t, c))).ToList();
        if (boundary.Count > 0)
            questions.Add(new("DEV-007", RuleVersion, $"Gjenkjent teknisk bevis: {Names(boundary.Select(x => Label(x.c.Kind)))}.",
                "Testene bruker lagring, meldinger eller GraphQL direkte.", [.. boundary.DistinctBy(x => (x.t.Method, x.c.Kind)).Take(8).Select(x => $"{Label(x.c.Kind)}: {x.c.Detail} ({x.t.Method}, linje {x.c.Line})")],
                "Viser hvilken grense testen berører, ikke at forretningsresultatet er riktig.", IsQuestion: false));

        // DEV-008: an always-true assertion.
        var trivial = analyzed.SelectMany(t => t.Checks.Where(c => c.Kind == DevCheckKind.Trivial).Select(c => (t, c))).ToList();
        if (trivial.Count > 0)
            questions.Add(new("DEV-008", RuleVersion, "Er testens tilsiktede verifikasjon fullstendig implementert?",
                "En påstand som alltid er sann, er funnet (mulig ufullstendig testverifikasjon).", [.. trivial.Take(8).Select(x => $"{x.c.Detail} — {Ref(x.t, x.c.Line)}")],
                "Testen kan ha andre, reelle kontroller; dette er ikke en feilet test."));

        // DEV-015 (narrow, oracle-validated): declared end-to-end, but the recognised verification includes an always-true assertion.
        var promised = trivial.Where(x => x.t.DeclaredEndToEnd is not null).Select(x => x.t).Distinct().ToList();
        if (promised.Count > 0)
            questions.Add(new("DEV-015", RuleVersion, "Testen er merket ende-til-ende, men den gjenkjente verifikasjonen er ufullstendig. Er hele flyten verifisert?",
                $"Merket som ende-til-ende ({promised[0].DeclaredEndToEnd}); gjenkjente kontroller: {Names(promised.SelectMany(t => t.Checks).Where(Real).Select(c => Label(c.Kind)))}, pluss en påstand som alltid er sann.",
                [.. promised.Take(8).Select(t => Ref(t, t.Line))],
                "En merkelapp er ikke bevis på en ende-til-ende-kjøring; vurderingen av hva som mangler, gjøres av en person."));

        // DEV-009: no recognised check at all (custom helpers or an unsupported library).
        var unknown = analyzed.Where(t => !t.Checks.Any(Real)).ToList();
        if (unknown.Count > 0)
            questions.Add(new("DEV-009", RuleVersion, $"{unknown.Count} av {tests.Count} tester har ingen gjenkjent kontroll — analysen er ufullstendig.",
                "Kontrollene ligger i egne hjelpemetoder eller et bibliotek katalogen ikke kjenner.",
                [.. unknown.Take(8).Select(t => t.Checks.FirstOrDefault(c => c.Kind == DevCheckKind.Custom) is { } c ? $"{t.Method}: {c.Detail}" : t.Method)],
                "Dette er ikke et funn: testene kan godt kontrollere noe.", IsQuestion: false));

        // DEV-013: access control.
        var access = analyzed.SelectMany(t => t.Checks.Where(c => c.Kind == DevCheckKind.Authorization).Select(c => (t, c))).ToList();
        if (access.Count > 0)
            questions.Add(new("DEV-013", RuleVersion, "Er relevant tilgangskontroll tilstrekkelig verifisert for den aktuelle testkonteksten?",
                "Testene kontrollerer svar på manglende tilgang (401/403 eller tilsvarende).", [.. access.DistinctBy(x => x.t.Method).Take(8).Select(x => Ref(x.t, x.c.Line))],
                "Hvilke roller og data testen dekker, kan ikke leses ut av mønsteret alene."));

        // DEV-014: a technical chain against emulators or containers instead of the real service.
        var simulated = doubles.Where(x => x.d.Kind is DevDoubleKind.Emulator or DevDoubleKind.Container).ToList();
        if (simulated.Count > 0 && (boundary.Count > 0 || tests.Any(t => t.DeclaredEndToEnd is not null)))
            questions.Add(new("DEV-014", RuleVersion, "Finnes det verifikasjon av den reelle tjenestegrensen i et egnet miljø?",
                $"Testene kjører mot {Names(simulated.Select(x => x.d.Target ?? x.d.Library))} i stedet for de virkelige tjenestene.",
                [.. simulated.DistinctBy(x => x.d.Target).Take(8).Select(x => $"{x.d.Target ?? x.d.Library} ({(x.d.Scope == DevEvidenceScope.Class ? "klassen" : x.t.Method)}, linje {x.d.Line})")],
                "En emulator er god teknisk dekning; om den virkelige tjenesten (Azure m.fl.) er verifisert, er ukjent."));

        // DEV-016 (2026-12-09): GraphQL exposure (introspection, Nitro, SDL) tested on the GraphQL setup itself, not on the service host in a named
        // environment. The tests then show that the setting works, not that the running service gets it from its environment.
        var description = source.Select(s => s.Verification?.ClassDescription).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d));
        var exposureWithoutHost = DeveloperTestReviewPlainLanguage.IsGraphQlExposure(shortName, display, description) && analyzed.Count > 0
            && !doubles.Any(x => x.d.Kind == DevDoubleKind.TestHost);
        if (exposureWithoutHost)
            questions.Add(new("DEV-016", RuleVersion, "Er det testet at den kjørende tjenesten slår dette av i de delte miljøene?",
                "Testene bygger GraphQL-oppsettet direkte (uten tjenestens vertsprogram i et navngitt miljø). De viser at innstillingen virker, ikke at tjenesten får den fra miljøet.",
                [.. analyzed.Take(8).Select(t => Ref(t, t.Line))],
                "Om tjenesten setter innstillingen fra miljøet, står i oppstartskoden (Program.cs): ingen av disse testene feiler hvis den kontrollen endres. Kontroller det i kilden eller mot en kjørende tjeneste."));

        var reasons = new List<string>();
        var priority = DevReviewPriority.Normal;
        if (analyzed.Count == 0) { priority = DevReviewPriority.NeedsClassification; reasons.Add("Ingen test i gruppen kunne analyseres."); }
        else if (promised.Count > 0) { priority = DevReviewPriority.High; reasons.Add("DEV-015: merket ende-til-ende med ufullstendig gjenkjent verifikasjon."); }
        else
        {
            if (trivial.Count > 0) reasons.Add("DEV-008: påstand som alltid er sann.");
            if (simulated.Count > 0 && questions.Any(q => q.Rule == "DEV-014")) reasons.Add("DEV-014: emulert tjenestegrense.");
            if (replaced.Count > 0) reasons.Add("DEV-004: avhengighet erstattet av testdobbel.");
            if (access.Count > 0) reasons.Add("DEV-013: tilgangskontroll.");
            if (exposureWithoutHost) reasons.Add("DEV-016: miljøkoblingen er ikke testet.");
            if (reasons.Count > 0) priority = DevReviewPriority.Medium;
        }

        // Most important question first (the review shows at most two; the rest stay one click away). Notes after questions.
        string[] order = ["DEV-015", "DEV-016", "DEV-008", "DEV-014", "DEV-005", "DEV-004", "DEV-013", "DEV-006"];
        questions = [.. questions.OrderBy(q => q.IsQuestion ? 0 : 1).ThenBy(q => Array.IndexOf(order, q.Rule) is var i and >= 0 ? i : order.Length).ThenBy(q => q.Rule, StringComparer.Ordinal)];
        var (facts, unknowns) = Explain(shortName, project, tests, analyzed, doubles, replaced, simulated, boundary, confirmed, unknown.Count, classScoped,
            source.Count(s => s.Verification is { Complete: false }));
        var kinds = Categories(tests, source);
        var plain = DeveloperTestReviewPlainLanguage.Explain(module, shortName, display, tests, source, questions.Select(q => q.Rule).ToHashSet(StringComparer.Ordinal), requirements);
        var fingerprint = Hash(string.Join("\n", tests.Select(t => $"{t.TestDefinitionId}:{t.SourceFingerprint}").Order(StringComparer.Ordinal))
            + $"\nrules:{RuleVersion}:{DeveloperTestEvidenceRules.Version}:{DeveloperTestReviewPlainLanguage.Version}\n" + string.Join(",", tests.SelectMany(t => t.Requirements.Select(r => $"{r.RequirementId}:{r.State}")).Order(StringComparer.Ordinal)));
        return new DevReviewGroup
        {
            GroupId = GroupIdOf(key), Module = module, Project = project, ClassName = outerClass, DisplayName = display,
            GroupingBasis = $"Testklassen {shortName} i testprosjektet {project} (modul {module}): kildens eget eierskap. {tests.Count} test(er) samlet i én gruppe (DEV-002, DEV-011).",
            Category = kinds, Tests = tests.Count, Analyzed = analyzed.Count, Priority = priority, PriorityReasons = reasons, Questions = questions, Facts = facts, Unknowns = unknowns,
            Track = plain.Track, TrackReason = plain.TrackReason, Title = plain.Title, About = plain.About, AboutBasis = plain.AboutBasis, Known = plain.Known,
            Meaning = plain.Meaning, NextStep = plain.NextStep, SuggestedStatus = plain.Suggested, PlainQuestions = plain.Questions, TestNames = plain.TestNames,
            CheckCounts = analyzed.SelectMany(t => t.Checks).GroupBy(c => c.Kind.ToString()).OrderBy(c => c.Key, StringComparer.Ordinal).ToDictionary(c => c.Key, c => c.Count()),
            DoubleCounts = doubles.GroupBy(x => x.d.Kind.ToString()).OrderBy(c => c.Key, StringComparer.Ordinal).ToDictionary(c => c.Key, c => c.Count()),
            ConfirmedRequirementLinks = confirmed.Count, EvidenceFingerprint = fingerprint, PrimaryFile = tests[0].FilePath,
        };
    }

    /// <summary>
    /// «Hva er testet av utviklerne?» and «Hva er ukjent?» in plain Bokmål, from fixed templates over the recognised evidence only: counts, kinds of
    /// check, hosts and simulated dependencies by their source names. Nothing is said about business behaviour the evidence does not show.
    /// </summary>
    private static (List<string> Facts, List<string> Unknowns) Explain(string shortName, string project, List<DevReviewTest> tests, List<DevReviewTest> analyzed,
        List<(DevReviewTest t, DevRecognizedDouble d)> doubles, List<(DevReviewTest t, DevRecognizedDouble d)> replaced, List<(DevReviewTest t, DevRecognizedDouble d)> simulated,
        List<(DevReviewTest t, DevRecognizedCheck c)> boundary, List<(DevReviewTest t, DevRequirementLink r)> confirmed, int withoutRecognisedCheck, bool classScoped, int partialSyntax)
    {
        var facts = new List<string>();
        var theories = tests.Count(t => t.InlineDataRows > 0 || t.DynamicData);
        facts.Add($"{tests.Count} utviklertest{(tests.Count == 1 ? "" : "er")} i testklassen {shortName} ({project}){(theories > 0 ? $", hvorav {theories} med flere datasett" : "")}.");
        var perKind = analyzed.SelectMany(t => t.Checks.Where(c => c.Kind is not (DevCheckKind.Trivial or DevCheckKind.Custom)).Select(c => c.Kind).Distinct().Select(k => (k, t)))
            .GroupBy(x => x.k).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => $"{Label(g.Key)} ({g.Count()} test{(g.Count() == 1 ? "" : "er")})").ToList();
        if (perKind.Count > 0) facts.Add($"Gjenkjente kontroller: {string.Join(", ", perKind)}.");
        if (doubles.Any(x => x.d.Kind == DevDoubleKind.ComponentHost)) facts.Add("Skjermbildet testes som komponent i bUnit, ikke i en kjørende applikasjon.");
        if (doubles.FirstOrDefault(x => x.d.Kind == DevDoubleKind.TestHost) is { d: { } host }) facts.Add($"Tjenesten startes i testen ({host.Target ?? "WebApplicationFactory"}), med testens egen konfigurasjon.");
        if (replaced.Count > 0) facts.Add($"Simulerte avhengigheter: {Names(replaced.Select(x => x.d.Target ?? x.d.Library))}.");
        if (simulated.Count > 0) facts.Add($"Kjører mot {Names(simulated.Select(x => x.d.Target ?? x.d.Library))} i stedet for de virkelige tjenestene.");
        if (boundary.Count > 0) facts.Add($"Testene bruker direkte: {Names(boundary.Select(x => Label(x.c.Kind)))}.");
        if (tests.FirstOrDefault(t => t.DeclaredEndToEnd is not null) is { } e2e) facts.Add($"Merket som ende-til-ende ({e2e.DeclaredEndToEnd}).");
        if (confirmed.Count > 0) facts.Add($"Knyttet til krav: {string.Join(", ", confirmed.Select(x => $"{x.r.RequirementId} ({x.r.Specifications[0]})").Distinct().Take(4))}.");

        var unknowns = new List<string> { "Om testene har kjørt og bestått, vises ikke her: dette er kildebevis, ikke kjøringer." };
        if (withoutRecognisedCheck > 0) unknowns.Add($"{withoutRecognisedCheck} test{(withoutRecognisedCheck == 1 ? "" : "er")} har kontroller BirkNext ikke gjenkjenner (egne hjelpemetoder).");
        if (classScoped && (replaced.Count > 0 || simulated.Count > 0)) unknowns.Add("Om hver enkelt test bruker de simulerte tjenestene, er ikke bekreftet (de er satt opp i klassen).");
        if (confirmed.Count == 0) unknowns.Add("Hvilket krav testene gjelder, er ikke bekreftet.");
        if (tests.Any(t => t.DeclaredEndToEnd is not null)) unknowns.Add("En ende-til-ende-merkelapp er ikke bevis på at hele flyten kjøres.");
        if (tests.Count > analyzed.Count) unknowns.Add($"{tests.Count - analyzed.Count} test{(tests.Count - analyzed.Count == 1 ? "" : "er")} ble lest før utviklertestgjennomgangen fantes (analyser kilden på nytt).");
        if (partialSyntax > 0) unknowns.Add($"{partialSyntax} test{(partialSyntax == 1 ? "" : "er")} ligger i filer BirkNext ikke kunne lese helt (nyere C#-syntaks): noen kontroller kan mangle.");
        return (facts, unknowns);
    }

    /// <summary>The group's evidence categories with their basis (several may apply). Declared, inferred and verified stay apart: a project kind is
    /// declared, a recognised host or boundary is inferred from syntax; nothing here is verified by a run.</summary>
    private static string Categories(List<DevReviewTest> tests, List<SourceTestDefinition> source)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        var doubles = tests.SelectMany(t => t.Doubles).ToList();
        var checks = tests.SelectMany(t => t.Checks).ToList();
        if (doubles.Any(d => d.Kind == DevDoubleKind.ComponentHost)) set.Add("UI-komponent");
        if (doubles.Any(d => d.Kind == DevDoubleKind.TestHost) || checks.Any(c => c.Kind == DevCheckKind.HttpStatus)) set.Add("API/HTTP");
        if (checks.Any(c => c.Kind == DevCheckKind.Messaging)) set.Add("Meldinger");
        if (checks.Any(c => c.Kind == DevCheckKind.Storage)) set.Add("Lagring");
        if (checks.Any(c => c.Kind == DevCheckKind.Authorization)) set.Add("Tilgang");
        if (tests.Any(t => t.DeclaredEndToEnd is not null)) set.Add("Merket ende-til-ende");
        foreach (var k in source.Select(s => s.Kind).Distinct())
            set.Add(k switch { TestKind.Unit => "Enhet", TestKind.Integration => "Integrasjon", TestKind.Contract => "Kontrakt", TestKind.FrontendComponent => "UI-komponent", _ => "Ukjent" });
        if (set.Count > 1) set.Remove("Ukjent");
        return string.Join(" · ", set);
    }

    /// <summary>
    /// A readable name from the source's own structure — never an invented business name: the folders between the test project and the file
    /// («Modules/Skole», «ReportIntake») and the class name in words without the «Tests» suffix (ReceivedReportsPageTests → «Received reports
    /// page»). Example: «Skole › Received reports page». The technical class name stays the group's reference.
    /// </summary>
    public static string DisplayNameOf(string filePath, string project, string className)
    {
        var parts = filePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        var at = parts.FindIndex(p => string.Equals(p, project, StringComparison.OrdinalIgnoreCase));
        var folders = at >= 0 ? parts.Skip(at + 1).Take(Math.Max(0, parts.Count - at - 2)).Where(f => !GenericFolders.Contains(f)).ToList() : [];
        var name = className;
        foreach (var suffix in new[] { "Tests", "Test", "Specs", "Spec" })
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal)) { name = name[..^suffix.Length]; break; }
        var words = Words(name);
        return folders.Count == 0 ? words : $"{string.Join(" › ", folders)} › {words}";
    }

    /// <summary>Folders that only organise test code (never a functional area).</summary>
    private static readonly HashSet<string> GenericFolders = new(StringComparer.OrdinalIgnoreCase) { "Modules", "Tests", "Test", "Unit", "Integration", "UnitTests", "IntegrationTests", "Infrastructure", "Helpers", "Fixtures" };

    /// <summary>PascalCase → words, first letter kept (ReceivedReportsPage → «Received reports page»; acronyms stay: «API», «GraphQL»).</summary>
    public static string Words(string pascal)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < pascal.Length; i++)
        {
            var c = pascal[i];
            var boundary = i > 0 && char.IsUpper(c) && (char.IsLower(pascal[i - 1]) || i + 1 < pascal.Length && char.IsLower(pascal[i + 1]) && char.IsUpper(pascal[i - 1]));
            if (boundary || i > 0 && char.IsDigit(c) && !char.IsDigit(pascal[i - 1])) sb.Append(' ');
            sb.Append(c);
        }
        var parts = sb.ToString().Replace('_', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts.Select((w, i) => i == 0 || w.Length > 1 && w.All(char.IsUpper) ? w : char.ToLowerInvariant(w[0]) + w[1..]));
    }

    private static List<string> UnsupportedLibraries(SourceTestInventory inventory) =>
        [.. inventory.Projects.SelectMany(p => p.Packages)
            .Where(p => DeveloperTestEvidenceRules.LookAlikes.Any(l => p.Contains(l, StringComparison.OrdinalIgnoreCase)))
            .Where(p => !DeveloperTestEvidenceRules.Libraries.Any(l => p.StartsWith(l.Package, StringComparison.OrdinalIgnoreCase)))
            .Where(p => !DeveloperTestEvidenceRules.NotLookAlikes.Any(n => p.StartsWith(n, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    public static string Label(DevCheckKind kind) => kind switch
    {
        DevCheckKind.HttpStatus => "HTTP-status", DevCheckKind.Equality => "likhet", DevCheckKind.Collection => "samling/antall", DevCheckKind.Boolean => "sann/usann",
        DevCheckKind.Null => "null", DevCheckKind.Exception => "unntak", DevCheckKind.Membership => "innhold", DevCheckKind.Ui => "UI", DevCheckKind.Storage => "lagring",
        DevCheckKind.Messaging => "meldinger", DevCheckKind.GraphQl => "GraphQL", DevCheckKind.Authorization => "tilgang", DevCheckKind.Trivial => "alltid sann",
        _ => "egen hjelpemetode",
    };

    public static string StatusLabel(DevReviewStatus s) => s switch
    {
        DevReviewStatus.NotReviewed => "Ikke vurdert", DevReviewStatus.NoFurtherTest => "Ingen ytterligere test foreslått", DevReviewStatus.PossibleGap => "Mulig dekningshull",
        DevReviewStatus.NeedsClarification => "Trenger avklaring", DevReviewStatus.ManualTestProposed => "Foreslå manuell test",
        DevReviewStatus.TechnicalTestProposed => "Send til teknisk vurdering", DevReviewStatus.NotRelevant => "Ikke relevant for manuell vurdering",
        _ => "Vurdering fullført",
    };

    public static string PriorityLabel(DevReviewPriority p) => p switch
    {
        DevReviewPriority.High => "Høy", DevReviewPriority.Medium => "Middels", DevReviewPriority.Normal => "Normal", _ => "Trenger klassifisering",
    };

    /// <summary>Statuses that need a rationale (a finding or a closing decision is never recorded without one).</summary>
    public static bool NeedsRationale(DevReviewStatus s) => s is not DevReviewStatus.NotReviewed;

    private static string Names(IEnumerable<string> values)
    {
        var list = values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return list.Count <= 4 ? string.Join(", ", list) : $"{string.Join(", ", list.Take(4))} og {list.Count - 4} til";
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
