using System.Text.RegularExpressions;

namespace BirkNext.TestEvidence;

/// <summary>
/// Developer Test Coverage Review for MANUAL testers (2026-12-03). Decides who a review group is for (its <see cref="DevReviewTrack"/>) and says, in
/// plain Bokmål, what it is about, what the developer tests show, what it means for a manual tester and what should happen next — from verified
/// sources only: the project's requirement titles, the developers' own class description (quoted), and a fixed, generic term list (English
/// development words → Norwegian; nothing project-specific). When those say too little, the text says so — never a convincing invented story.
/// Technical names (types, libraries, rule ids) stay in the evidence, not here.
/// </summary>
public static class DeveloperTestReviewPlainLanguage
{
    public const int Version = 2; // 2: GraphQL exposure (introspection, Nitro, SDL) is its own technical kind (2026-12-09)

    private sealed record Term(string Label, string? Definition);

    /// <summary>What a user sees (a UI part): the group is about something users meet directly.</summary>
    private static readonly Dictionary<string, Term> UiKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["page"] = new("Skjermbilde", null), ["view"] = new("Skjermbilde", null), ["component"] = new("Skjermelement", null), ["dialog"] = new("Dialog", null),
        ["section"] = new("Skjermseksjon", null), ["card"] = new("Skjermkort", null), ["table"] = new("Tabell", null), ["menu"] = new("Meny", null),
        ["toolbar"] = new("Verktøylinje", null), ["chart"] = new("Diagram", null), ["layout"] = new("Sideoppsett", null), ["form"] = new("Skjema", null),
        ["header"] = new("Toppfelt", null), ["row"] = new("Tabellrad", null),
    };

    /// <summary>Technical parts (a term → a label and a one-line generic definition a non-developer can read).</summary>
    private static readonly Dictionary<string, Term> TechKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["handler"] = new("Teknisk behandler", "en del av koden som behandler forespørsler før de når selve funksjonen"),
        ["middleware"] = new("Mellomvare", "en del av koden som behandler alle forespørsler før de når selve funksjonen"),
        ["serializer"] = new("Dataformat", "hvordan data skrives og leses mellom systemer"), ["serialization"] = new("Dataformat", "hvordan data skrives og leses mellom systemer"),
        ["converter"] = new("Dataformat", "hvordan data skrives og leses mellom systemer"), ["json"] = new("Dataformat", "hvordan data skrives og leses mellom systemer"),
        ["wire"] = new("Dataformat", "hvordan data skrives og leses mellom systemer"),
        ["options"] = new("Konfigurasjon", "innstillinger tjenesten startes med"), ["configuration"] = new("Konfigurasjon", "innstillinger tjenesten startes med"),
        ["settings"] = new("Konfigurasjon", "innstillinger tjenesten startes med"), ["startup"] = new("Oppstart", "hvordan tjenesten settes opp når den starter"),
        ["program"] = new("Oppstart", "hvordan tjenesten settes opp når den starter"), ["host"] = new("Oppstart", "hvordan tjenesten settes opp når den starter"),
        ["extensions"] = new("Teknisk oppsett", "hvordan delene av tjenesten kobles sammen"), ["registration"] = new("Teknisk oppsett", "hvordan delene av tjenesten kobles sammen"),
        // 2026-12-09: what a GraphQL service tells about itself (US 52854): a security setting, not a data contract.
        ["introspection"] = Exposure, ["nitro"] = Exposure, ["sdl"] = Exposure,
        ["health"] = new("Helsesjekk", "hvordan driften ser om tjenesten fungerer"), ["logging"] = new("Logging og overvåking", "hva tjenesten skriver til logger og overvåking"),
        ["telemetry"] = new("Logging og overvåking", "hva tjenesten skriver til logger og overvåking"), ["metric"] = new("Logging og overvåking", "hva tjenesten skriver til logger og overvåking"),
        ["metrics"] = new("Logging og overvåking", "hva tjenesten skriver til logger og overvåking"),
        ["migration"] = new("Databasestruktur", "hvordan databasen er bygd opp"), ["seed"] = new("Databasestruktur", "hvordan databasen er bygd opp"),
        ["schema"] = new("Teknisk kontrakt", "den avtalte formen på data mellom systemer"), ["cache"] = new("Mellomlagring", "midlertidig lagring for å gjøre tjenesten raskere"),
        ["retry"] = new("Gjentak ved feil", "hva tjenesten gjør når et kall feiler"), ["outbox"] = new("Meldingsutsending", "hvordan meldinger til andre tjenester sendes sikkert"),
        ["client"] = new("Integrasjonsklient", "hvordan tjenesten kaller en annen tjeneste"), ["repository"] = new("Datalagring", "hvordan data lagres og leses i databasen"),
        ["consumer"] = new("Meldingsmottak", "hvordan tjenesten tar imot meldinger fra andre tjenester"), ["listener"] = new("Meldingsmottak", "hvordan tjenesten tar imot meldinger fra andre tjenester"),
        ["receiver"] = new("Meldingsmottak", "hvordan tjenesten tar imot meldinger fra andre tjenester"), ["publisher"] = new("Meldingsutsending", "hvordan tjenesten sender meldinger til andre tjenester"),
        ["sender"] = new("Meldingsutsending", "hvordan tjenesten sender meldinger til andre tjenester"), ["producer"] = new("Meldingsutsending", "hvordan tjenesten sender meldinger til andre tjenester"),
        ["mapper"] = new("Dataomforming", "hvordan data gjøres om fra én form til en annen"), ["mapping"] = new("Dataomforming", "hvordan data gjøres om fra én form til en annen"),
        ["snapshot"] = new("Teknisk kontrakt", "den avtalte formen på data mellom systemer"), ["baseline"] = new("Teknisk kontrakt", "den avtalte formen på data mellom systemer"),
        ["contract"] = new("Teknisk kontrakt", "den avtalte formen på data mellom systemer"), ["pin"] = new("Teknisk kontrakt", "den avtalte formen på data mellom systemer"),
        ["guard"] = new("Teknisk sperre", "en kontroll som hindrer at noe endres ved et uhell"), ["architecture"] = new("Teknisk sperre", "en kontroll som hindrer at noe endres ved et uhell"),
        ["endpoint"] = new("API", "et punkt andre systemer kaller tjenesten gjennom"), ["endpoints"] = new("API", "et punkt andre systemer kaller tjenesten gjennom"),
        ["controller"] = new("API", "et punkt andre systemer kaller tjenesten gjennom"), ["concurrency"] = new("Samtidighet", "hva som skjer når mange ting skjer samtidig"),
        ["performance"] = new("Ytelse", "hvor raskt tjenesten svarer"),
    };

    /// <summary>Words of a business rule or a user-facing behaviour (the group may be about something a manual tester can test).</summary>
    private static readonly Dictionary<string, string> BusinessKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["duplicate"] = "Duplikatbehandling", ["idempotency"] = "Duplikatbehandling", ["access"] = "Tilgang", ["permission"] = "Tilgang", ["tier"] = "Tilgang",
        ["privacy"] = "Personvern", ["leak"] = "Personvern", ["correction"] = "Korrigering", ["lock"] = "Periodelås", ["locking"] = "Periodelås",
        ["search"] = "Søk", ["filter"] = "Filtrering", ["intake"] = "Mottak", ["ingest"] = "Mottak", ["ingestion"] = "Mottak", ["report"] = "Rapport",
        ["reports"] = "Rapporter", ["status"] = "Status", ["transition"] = "Statusoverganger", ["validation"] = "Validering", ["rule"] = "Regler",
        ["rules"] = "Regler", ["policy"] = "Regler", ["security"] = "Sikkerhet",
    };

    private static readonly Term Exposure = new("GraphQL-eksponering", "hva en GraphQL-tjeneste viser om seg selv: introspeksjon, nettleser-IDE-en Nitro og nedlasting av skjemaet");

    private static readonly Regex ExposureText = new(@"\bintrospe[ck]|\bNitro\b|\bBanana\s*Cake\s*Pop\b|\bschema\s+download|\bSDL\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>2026-12-09: whether a group is about GraphQL exposure — its name or folders say introspection, Nitro or SDL, or the developers' class
    /// description does. Generic words only; nothing project-specific.</summary>
    public static bool IsGraphQlExposure(IEnumerable<string> words, string? description) =>
        words.Any(w => w is "introspection" or "nitro" or "sdl") || description is not null && ExposureText.IsMatch(description);

    /// <summary>The same check from a group's class name, display name and the developers' description (used by the engine for DEV-016).</summary>
    public static bool IsGraphQlExposure(string shortName, string displayName, string? description) =>
        IsGraphQlExposure(DeveloperTestReviewEngine.Words(Strip(shortName)).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Concat(displayName.Split('›').SelectMany(f => DeveloperTestReviewEngine.Words(f.Trim()).Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .Select(w => w.ToLowerInvariant()), description);

    /// <summary>Test-support code: never a functionality to review.</summary>
    private static readonly HashSet<string> SupportWords = new(StringComparer.OrdinalIgnoreCase) { "helper", "helpers", "fixture", "fixtures", "builder", "builders", "support", "testutilities", "fakes", "mocks", "stubs" };

    private static readonly Regex RequirementId = new(@"\b(?:FR|NFR|US|SC)-?\d{1,4}\b", RegexOptions.CultureInvariant);

    /// <summary>The plain-language view of one group.</summary>
    public sealed record View(DevReviewTrack Track, string TrackReason, string Title, List<string> About, string AboutBasis, List<string> Known, string Meaning, string NextStep,
        DevReviewStatus Suggested, List<string> Questions, List<string> TestNames);

    public static View Explain(string module, string shortName, string displayName, List<DevReviewTest> tests, List<SourceTestDefinition> source,
        IReadOnlyCollection<string> firedRules, IReadOnlyList<(string RequirementId, string Path, string Title)>? requirements)
    {
        var name = Strip(shortName);
        var words = DeveloperTestReviewEngine.Words(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant()).ToList();
        var folders = displayName.Split('›').Select(f => f.Trim()).SkipLast(1).ToList();
        var allWords = words.Concat(folders.SelectMany(f => DeveloperTestReviewEngine.Words(f).Split(' ')).Select(w => w.ToLowerInvariant())).ToList();
        var description = source.Select(s => s.Verification?.ClassDescription).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d));
        var doubles = tests.SelectMany(t => t.Doubles).ToList();
        var checks = tests.SelectMany(t => t.Checks).ToList();
        var ui = doubles.Any(d => d.Kind == DevDoubleKind.ComponentHost);
        var replaced = doubles.Any(d => d.Kind is DevDoubleKind.Substitute or DevDoubleKind.MockObject or DevDoubleKind.Fake or DevDoubleKind.HttpStub);
        var emulated = doubles.Any(d => d.Kind is DevDoubleKind.Emulator or DevDoubleKind.Container);
        var declaredE2E = tests.Any(t => t.DeclaredEndToEnd is not null);
        var trivial = checks.Any(c => c.Kind == DevCheckKind.Trivial);
        var contract = source.Any(s => s.Kind == TestKind.Contract);

        // Requirement ids the tests or the developers' description name (a mention — used only to EXPLAIN, never as a coverage claim).
        var ids = tests.SelectMany(t => t.Requirements.Select(r => r.RequirementId))
            .Concat(description is null ? [] : RequirementId.Matches(description).Select(m => Regex.Replace(m.Value, "^([A-Z]+)-?", "$1-")))
            .Select(i => i.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal).ToList();
        var known = requirements is null ? [] : ids.SelectMany(id => requirements.Where(r => string.Equals(r.RequirementId, id, StringComparison.OrdinalIgnoreCase)
                && r.Path.Replace('\\', '/').StartsWith(module + "/", StringComparison.OrdinalIgnoreCase)).Select(r => (Id: id, r.Path, r.Title)))
            .GroupBy(r => r.Id).Select(g => g.ToList()).ToList();

        var uiKind = words.LastOrDefault(w => UiKinds.ContainsKey(w)) is { } u ? UiKinds[u] : null;
        var techWord = allWords.FirstOrDefault(w => TechKinds.ContainsKey(w));
        var tech = techWord is null ? null : TechKinds[techWord];
        if (IsGraphQlExposure(allWords, description)) tech = Exposure;
        var exposure = ReferenceEquals(tech, Exposure);
        var auth = allWords.Any(w => w is "auth" or "authentication" or "apikey") || words.Contains("api") && words.Contains("key");
        var business = allWords.Where(w => BusinessKinds.ContainsKey(w)).Select(w => BusinessKinds[w]).Distinct().ToList();
        var support = allWords.Any(SupportWords.Contains);

        // ── Track (in this order; the reason is said) ──
        DevReviewTrack track; string reason;
        if (support) { track = DevReviewTrack.SupportingEvidence; reason = "Hjelpekode for testene (navnet eller mappen sier det), ikke en egen funksjon."; }
        else if (ui) { track = DevReviewTrack.Manual; reason = "Gjelder et skjermbilde brukerne ser (komponenttest)."; }
        else if (tech is not null || auth && words.Contains("handler") || contract)
        { track = DevReviewTrack.Technical; reason = contract && !exposure ? "Kontrakttester: den tekniske formen på data mellom systemer." : $"Gjelder en teknisk del ({(auth ? "autentisering" : tech!.Label.ToLowerInvariant())}), ikke noe brukerne gjør direkte."; }
        else if (declaredE2E) { track = DevReviewTrack.Technical; reason = "Merket som ende-til-ende, men kjøres gjennom tekniske grensesnitt: en teknisk tester bør vurdere den."; }
        else if (ids.Count > 0 && (business.Count > 0 || known.Count > 0)) { track = DevReviewTrack.Manual; reason = "Forretningsregel som testene eller utviklernes beskrivelse knytter til et krav."; }
        else if (business.Contains("Tilgang") || business.Contains("Personvern") || checks.Any(c => c.Kind == DevCheckKind.Authorization))
        { track = ids.Count > 0 ? DevReviewTrack.Manual : DevReviewTrack.NeedsClassification; reason = ids.Count > 0 ? "Tilgang eller beskyttet informasjon, knyttet til et krav." : "Gjelder tilgang eller beskyttet informasjon, men kilden knytter det ikke til et krav eller et brukerscenario."; }
        else if (business.Count > 0) { track = DevReviewTrack.NeedsClassification; reason = $"Ser ut til å gjelde {string.Join(", ", business).ToLowerInvariant()}, men kilden knytter det ikke til et krav."; }
        else { track = DevReviewTrack.NeedsClassification; reason = "Kilden sier for lite om hva dette gjelder."; }

        // ── Title: the kind in Norwegian + the source's own name ──
        var sourceName = DeveloperTestReviewEngine.Words(name);
        var label = track == DevReviewTrack.Technical && auth ? "Autentisering" : uiKind?.Label ?? (track == DevReviewTrack.Technical ? tech?.Label ?? (declaredE2E ? "Ende-til-ende (teknisk)" : "Teknisk del") : null)
            ?? (words.LastOrDefault(BusinessKinds.ContainsKey) is { } head ? BusinessKinds[head] : null) // the class name's head noun is its most specific word
            ?? business.FirstOrDefault() ?? (track == DevReviewTrack.SupportingEvidence ? "Hjelpekode for tester" : null);
        var title = label is null ? $"{sourceName} — {module}" : $"{label}: {sourceName} — {module}";

        // ── Hva handler dette om? ──
        var about = new List<string>(); var basis = new List<string>();
        foreach (var r in known.Take(2))
        {
            if (r.Count == 1) about.Add($"Gjelder kravet {r[0].Id} «{r[0].Title}» ({SpecName(r[0].Path)}).");
            else about.Add($"Nevner {r[0].Id}, som finnes i {r.Count} spesifikasjoner i {module} ({string.Join(", ", r.Select(x => SpecName(x.Path)))}) — det er ikke avklart hvilken.");
            basis.Add("kravkatalogen");
        }
        if (description is not null) { about.Add($"Utviklernes beskrivelse (engelsk): «{description}»"); basis.Add("utviklernes beskrivelse"); }
        if (track == DevReviewTrack.Technical && (auth || tech is not null))
        {
            about.Add(auth ? $"Dette gjelder autentisering i {module}: hvordan brukere eller systemer identifiserer seg før de får tilgang til tjenesten."
                : $"Dette gjelder {tech!.Label.ToLowerInvariant()} i {module}: {tech.Definition}.");
            basis.Add("begrepslisten");
        }
        else if (uiKind is not null) { about.Add($"Dette gjelder et {uiKind.Label.ToLowerInvariant()} i {module} som heter «{sourceName}» i koden."); basis.Add("begrepslisten"); }
        if (about.Count == 0) { about.Add($"Kilden sier lite om hva dette gjelder utover navnet «{sourceName}» i {module}."); basis.Add("kilden sier lite"); }

        // ── Hva vet vi fra utviklertestene? (plain, no type or library names) ──
        var plain = new List<string>();
        var theories = tests.Count(t => t.InlineDataRows > 0 || t.DynamicData);
        plain.Add($"Det finnes {tests.Count} utviklertest{(tests.Count == 1 ? "" : "er")} for dette{(theories > 0 ? $", {theories} av dem prøver flere varianter" : "")}.");
        var said = checks.Where(c => c.Kind is not (DevCheckKind.Trivial or DevCheckKind.Custom)).GroupBy(c => c.Kind).OrderByDescending(g => g.Count()).Select(g => CheckWords(g.Key)).Distinct().Take(4).ToList();
        if (said.Count > 0) plain.Add($"Testene kontrollerer blant annet {Join(said)}.");
        if (ui) plain.Add("Skjermbildet prøves alene, uten resten av applikasjonen.");
        if (replaced) plain.Add("Testene bruker simulerte versjoner av andre deler av systemet, ikke de ekte.");
        if (emulated) plain.Add("Testene kjører mot erstatninger for skytjenester (emulatorer), ikke de ekte tjenestene.");
        if (doubles.Any(d => d.Kind == DevDoubleKind.TestHost)) plain.Add("Tjenesten startes i testen med testens eget oppsett.");
        if (declaredE2E && trivial) plain.Add("Testen sier at den kontrollerer hele flyten, men en av kontrollene er alltid sann: den stopper før slutten.");
        else if (trivial) plain.Add("Minst én kontroll er alltid sann og kontrollerer derfor ingenting.");
        if (tests.Any(t => t.Checks.All(c => c.Kind is DevCheckKind.Trivial or DevCheckKind.Custom))) plain.Add("Noen tester kontrollerer på en måte BirkNext ikke kan lese.");

        // ── Hva betyr dette for deg? Hva bør skje videre? One decision. ──
        string meaning, next; DevReviewStatus suggested;
        var realChecked = checks.Any(c => c.Kind is DevCheckKind.Storage or DevCheckKind.Messaging) && !replaced;
        switch (track)
        {
            case DevReviewTrack.Manual when ui:
                meaning = replaced ? "Dette er noe brukerne ser. Utviklertestene prøver skjermbildet med simulerte tjenester, så samspillet med de ekte tjenestene og brukernes tilganger er ikke vist her."
                    : "Dette er noe brukerne ser. Utviklertestene prøver skjermbildet alene, ikke i den kjørende applikasjonen.";
                next = "Vurder om skjermbildet er prøvd med ekte data og riktige tilganger. Foreslå en manuell test hvis det ikke er det.";
                suggested = DevReviewStatus.ManualTestProposed; break;
            case DevReviewTrack.Manual:
                meaning = realChecked ? "Dette er en forretningsregel. Utviklertestene kontrollerer den mot ekte lagring eller meldinger, men ikke gjennom brukergrensesnittet."
                    : "Dette er en forretningsregel. Utviklertestene kontrollerer den teknisk; om den er prøvd i et brukerscenario, er ikke vist her.";
                next = realChecked ? "Bekreft om regelen også er dekket av et brukerscenario. Foreslå en manuell test bare hvis brukerne merker forskjellen."
                    : "Bekreft om regelen er prøvd i et brukerscenario. Foreslå en manuell test hvis den ikke er det.";
                suggested = realChecked ? DevReviewStatus.NoFurtherTest : DevReviewStatus.ManualTestProposed; break;
            case DevReviewTrack.Technical:
                meaning = declaredE2E && trivial ? "Du trenger normalt ikke vurdere den tekniske koden. Men testen sier at den kontrollerer hele flyten og gjør det ikke — det kan bety at flyten ikke er testet."
                    : "Du trenger normalt ikke vurdere dette selv: det gjelder en teknisk del, ikke noe brukerne gjør direkte.";
                next = "La en teknisk tester vurdere det. Be om en manuell test bare hvis et konkret bruker- eller forretningsscenario er berørt.";
                suggested = DevReviewStatus.TechnicalTestProposed; break;
            case DevReviewTrack.SupportingEvidence:
                meaning = "Dette er hjelpekode for testene, ikke en funksjon i systemet.";
                next = "Ingen manuell vurdering anbefalt.";
                suggested = DevReviewStatus.NotRelevant; break;
            default:
                meaning = "Kilden sier for lite til at BirkNext kan si om dette angår brukerne.";
                next = "Spør en utvikler hva dette gjelder, eller la det ligge som støttebevis.";
                suggested = DevReviewStatus.NeedsClarification; break;
        }

        // ── At most two questions in plain words, from the rules that fired ──
        var questions = new List<string>();
        foreach (var rule in new[] { "DEV-015", "DEV-016", "DEV-005", "DEV-013", "DEV-006", "DEV-014", "DEV-004", "DEV-008" })
        {
            if (!firedRules.Contains(rule) || questions.Count == 2) continue;
            if (track == DevReviewTrack.Technical && rule is "DEV-004" or "DEV-005") continue; // a technical double is a technical tester's question
            if (rule == "DEV-008" && firedRules.Contains("DEV-015")) continue;
            questions.Add(rule switch
            {
                "DEV-015" => "Testen sier at hele flyten kontrolleres, men stopper før slutten. Er hele flyten testet et annet sted?",
                "DEV-016" => "Er det kontrollert mot en kjørende tjeneste i Dev eller QA at dette er slått av der?",
                "DEV-005" => "Er skjermbildet prøvd sammen med de ekte tjenestene og med riktige brukertilganger?",
                "DEV-013" => "Er det kontrollert at brukere uten tilgang blir avvist i dette tilfellet?",
                "DEV-006" => "Er det kontrollert at resultatet blir riktig — ikke bare at tjenesten svarer?",
                "DEV-014" => "Er dette prøvd mot de ekte tjenestene i et testmiljø?",
                "DEV-004" => "Er samspillet med de andre delene av systemet kontrollert i et testmiljø?",
                _ => "Er testen ferdig skrevet? En av kontrollene er alltid sann.",
            });
        }

        var names = tests.Select(t => Sentence(t.Method)).Where(n => n.Length > 0).Distinct().Take(4).ToList();
        return new(track, reason, title, about, string.Join(", ", basis.Distinct()), plain, meaning, next, suggested, questions, names);
    }

    public static string TrackLabel(DevReviewTrack t) => t switch
    {
        DevReviewTrack.Manual => "Til manuell vurdering", DevReviewTrack.Technical => "Teknisk vurdering", DevReviewTrack.SupportingEvidence => "Kun støttebevis",
        _ => "Trenger klassifisering",
    };

    private static string CheckWords(DevCheckKind kind) => kind switch
    {
        DevCheckKind.Equality => "at verdier blir som forventet", DevCheckKind.Collection => "antall og lister", DevCheckKind.Membership => "at bestemt innhold finnes",
        DevCheckKind.Boolean => "at betingelser stemmer", DevCheckKind.Null => "at noe finnes eller mangler", DevCheckKind.Exception => "at feil håndteres",
        DevCheckKind.HttpStatus => "svarkoder fra tjenesten", DevCheckKind.Ui => "hva skjermbildet viser", DevCheckKind.Storage => "at data blir lagret eller lest",
        DevCheckKind.Messaging => "meldinger mellom tjenester", DevCheckKind.GraphQl => "svar fra GraphQL-grensesnittet", DevCheckKind.Authorization => "at brukere uten tilgang avvises",
        _ => "",
    };

    private static string Join(List<string> parts) => parts.Count <= 1 ? string.Concat(parts) : $"{string.Join(", ", parts.Take(parts.Count - 1))} og {parts[^1]}";

    private static string Strip(string className)
    {
        foreach (var suffix in new[] { "Tests", "Test", "Specs", "Spec" })
            if (className.Length > suffix.Length && className.EndsWith(suffix, StringComparison.Ordinal)) return className[..^suffix.Length];
        return className;
    }

    private static string SpecName(string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        var at = Array.IndexOf(parts, "specs");
        return at >= 0 && at + 1 < parts.Length ? parts[at + 1] : path;
    }

    /// <summary>A test method's name as a sentence («Search_FiltersByNameOrBirkId» → «Search filters by name or birk id»).</summary>
    public static string Sentence(string method)
    {
        var parts = method.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(DeveloperTestReviewEngine.Words);
        var text = string.Join(" — ", parts);
        return text.Length > 120 ? text[..119] + "…" : text;
    }
}
