using System.Globalization;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>
/// Proof of concept, scope 1–7 (2026-12-14): flows from code («Forslag fra kode») and by hand («Manuell»), «Oppdater fra nyeste kall» with the
/// old/new diff, «Neste steg» and flows per source with their history on Oversikt, «Sjekk oppsettet», the check before «Godkjenn og send»
/// (approved flows, Test Data, output scan, lock file, compile), named identities and errors that name the place to fix them in Azure DevOps.
/// Calls no environment: the checks are local, the compile is a local dotnet build, and git only talks to the repository.
/// </summary>
public sealed partial class HeadlessE2eService
{
    public const string FlowsHref = "/headless-e2e/flows";
    public const string ReviewHref = "/headless-e2e/review";
    private const string GitSourcesHref = HeadlessE2ePrerequisites.GitSourcesHref;
    private const string PipelinesIdentitiesHref = HeadlessE2ePrerequisites.PipelinesIdentitiesHref;
    private const string TargetEnvironmentsHref = HeadlessE2ePrerequisites.TargetEnvironmentsHref;
    private const string TestDataIntegrationHref = HeadlessE2ePrerequisites.TestDataIntegrationHref;
    private const string ResultsHref = HeadlessE2ePrerequisites.ResultsHref;
    /// <summary>Test Data «negative-verdier»: values that never exist in QA (BirkId B000-0000 and the barnRegistreringId M2LB would calculate from it), only for negative lookups.</summary>
    public const string NegativeValuesPrefix = "{testdata:negative-verdier/";

    // ── Azure DevOps links ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Links into the Azure DevOps project of <paramref name="repositoryUrl"/> (https://dev.azure.com/org/project/_git/repo); nulls elsewhere.</summary>
    public static HeadlessE2eAzureLinks Links(string repositoryUrl)
    {
        if (!Uri.TryCreate(repositoryUrl, UriKind.Absolute, out var uri) || !uri.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase)) return new(null, null, null, null, null);
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        var git = Array.IndexOf(parts, "_git");
        if (git < 2 || git + 1 >= parts.Length) return new(null, null, null, null, null);
        var project = $"https://dev.azure.com/{string.Join('/', parts[..git])}";
        var repo = parts[git + 1];
        return new($"{project}/_library?itemType=VariableGroups", $"{project}/_build", $"{project}/_settings/repositories?repo={Uri.EscapeDataString(repo)}",
            $"{project}/_git/{repo}", $"{project}/_build?view=folders&newPipeline=true");
    }

    /// <summary>What the tester does about a send or prepare refusal, and where (from the plain sentence <see cref="HeadlessE2eGit.Explain"/> gives).</summary>
    public static (string? Text, string? Href) Fix(string message, HeadlessE2eAzureLinks links)
    {
        bool Has(string w) => message.Contains(w, StringComparison.OrdinalIgnoreCase);
        if (Has("ikke logget inn")) return ("Åpne repoet i Azure DevOps og klon det én gang med git på denne maskinen; da husker Git Credential Manager påloggingen.", links.Repository);
        if (Has("skrivetilgang")) return ("Be eieren om Contribute på repoet (Prosjektinnstillinger › Repositories › Security).", links.RepositorySettings);
        if (Has("finnes ikke på adressen")) return ("Sjekk navnet på repoet i Azure DevOps og rett adressen under System Settings › Git Sources.", links.RepositorySettings ?? GitSourcesHref);
        if (Has("Git for Windows") || Has("git ble ikke") || Has("Git Credential Manager mangler")) return ("Installer Git for Windows med Git Credential Manager.", GitSourcesHref);
        if (Has("Generer på nytt")) return ("Gå til Generer og gjennomgå og generer på nytt.", ReviewHref);
        return (null, null);
    }

    /// <summary>A blocked result's fix: the variable group for a missing password or sign-in variable, Target Environments for the environment, QA for a role.</summary>
    private HeadlessE2eFlowResultView WithFix(HeadlessE2eFlowResultView f, HeadlessE2eAzureLinks links)
    {
        if (f.Status != HeadlessE2eStatus.Blokkert) return f;
        var message = f.Message;
        bool Has(string w) => message.Contains(w, StringComparison.Ordinal);
        (string? Text, string? Href) fix = f.Cause switch
        {
            "Innlogging" when Has("E2E_TEST_PASSWORD") || Has("IDPORTEN_TEST_") || Has("_PID") =>
                ($"Legg den manglende variabelen inn i variabelgruppen {store.Read().VariableGroup} (hemmelig verdi), og gi pipelinen tilgang.", links.VariableGroups),
            "Innlogging" => ("Passordet kan være utløpt eller kontoen låst. Bytt passordet i variabelgruppen og kjør pipelinen igjen.", links.VariableGroups),
            "Rolle" => ("Testkontoen (eller identiteten) mangler rollen eller tilgangen i QA. Be tilgangsforvalteren om den, og kjør igjen.", null),
            "Testdata" => ("Rett barnet eller testdataene i Test Data.", TestDataIntegrationHref),
            "Miljø" => ("Sjekk det aktive QA-miljøet i Target Environments.", TargetEnvironmentsHref),
            _ => (null, null),
        };
        return fix.Text is null ? f : f with { FixText = fix.Text, FixHref = fix.Href };
    }

    // ── Oppsett: datasettet, identitetene og forutsetningene som kom med PoC-en ────────────────────────────────────────────────

    /// <summary>Where the integration flow's child and reporter come from (shown in Test Data).</summary>
    public const string IntegrationDataset =
        "Test Data › Altinn: syntetiske Test-Norge-barn (AltinnTestDataProvider › SyntheticChildren) og innsenderen fra Skolenærvær-standardene " +
        "(SkoleNaervaerTestIdentityDefaults). Det samme datasettet som testplanen «" + HeadlessE2eSeedFlows.PlanName + "» bruker.";

    private static string StatusText(HeadlessE2eStatus status) => status switch
    {
        HeadlessE2eStatus.Bestatt => "Bestått",
        HeadlessE2eStatus.Feilet => "Feilet",
        HeadlessE2eStatus.Blokkert => "Blokkert",
        HeadlessE2eStatus.IkkeKjort => "Ikke kjørt",
        HeadlessE2eStatus.IkkeImplementert => "Ikke implementert",
        _ => status.ToString(),
    };

    /// <summary>The named identities the approved flows use, for qa.json (name → account; never a password).</summary>
    private static SortedDictionary<string, E2eIdentityEntry>? Identities(HeadlessE2eState s, IReadOnlyList<E2eFlow> approved)
    {
        var used = approved.SelectMany(f => f.Steps).Select(st => st.Identity).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var entries = s.Identities.Where(i => used.Contains(i.Name) && i.Account.Length > 0).ToList();
        if (entries.Count == 0) return null;
        var map = new SortedDictionary<string, E2eIdentityEntry>(StringComparer.Ordinal);
        foreach (var i in entries) map[i.Name] = new E2eIdentityEntry(i.Account);
        return map;
    }

    /// <summary>The identities besides the test account, and «testbruker01 har ViewReport for integrasjonsbarnet» when the Skolenærvær flow exists.</summary>
    private IEnumerable<HeadlessE2ePrerequisite> MorePrerequisites(HeadlessE2eState s)
    {
        foreach (var identity in IdentityViews(s).Where(i => !i.Primary))
            yield return new($"identity-{identity.Name}", $"Identiteten «{identity.Name}»", identity.State, identity.StateText,
                identity.Detail, identity.State == HeadlessE2ePrerequisiteState.Missing ? HeadlessE2ePrerequisites.PipelinesText : null, identity.State == HeadlessE2ePrerequisiteState.Missing ? PipelinesIdentitiesHref : null,
                [identity.PasswordVariable, s.VariableGroup]);
        if (Records().All(r => r.Draft.FlowId != HeadlessE2eSeedFlows.SkolenaervaerId)) yield break;
        var account = TestAccount(s) is { Length: > 0 } a ? a.Split('@')[0] : "Testkontoen";
        // 2026-12-15 («too much text»): a short title; who and what access is in the detail.
        const string title = "ViewReport for integrasjonsbarnet";
        var flow = s.Runs.Select(r => (run: r, flow: r.Flows.FirstOrDefault(f => f.FlowId == HeadlessE2eSeedFlows.SkolenaervaerId && f.Message != HeadlessE2eResultMapper.NotInFile)))
            .FirstOrDefault(x => x.flow is not null);
        var read = flow.flow?.Steps.FirstOrDefault(st => st.Number == 6);
        yield return s.IntegrationChildRegistrering.Length == 0
            ? new("integration-viewreport", title, HeadlessE2ePrerequisiteState.Missing, "barnRegistreringId mangler",
                "Rapportlesingen (reportMonth) trenger integrasjonsbarnets barnRegistreringId i M2LB QA.", HeadlessE2ePrerequisites.TestDataText, TestDataIntegrationHref)
            : read is { Status: HeadlessE2eStatus.Blokkert } && read.Detail.Contains("tilgang", StringComparison.OrdinalIgnoreCase)
                ? new("integration-viewreport", title, HeadlessE2ePrerequisiteState.Missing, "Mangler (Blokkert: rolle i siste kjøring)", read.Detail,
                    "Be tilgangsforvalteren gi testkontoen ViewReport for integrasjonsbarnet i SkoleService (QA), og kjør igjen.")
                : read is { Status: HeadlessE2eStatus.Bestatt or HeadlessE2eStatus.Feilet }
                    ? new("integration-viewreport", title, HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({Date(flow.run.RunStartedAt ?? flow.run.ImportedAt)})",
                        "Testkontoen leste rapportmåneden for barnet (readable: true).")
                    : new("integration-viewreport", title, HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                        $"SkoleService vurderer ViewReport per barn. {account} må ha tilgangen for integrasjonsbarnet; første nattlige kjøring bekrefter den.");
    }

    // ── Identities ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The test account first (primary, E2E_TEST_PASSWORD), then each named identity with its own variable and its state.</summary>
    private IReadOnlyList<HeadlessE2eIdentityView> IdentityViews(HeadlessE2eState s)
    {
        var account = TestAccount(s);
        var primaryName = account.Contains('@') ? account[..account.IndexOf('@')] : account.Length > 0 ? account : "testbruker01";
        var list = new List<HeadlessE2eIdentityView>
        {
            new(primaryName, account, E2eIdentities.PrimaryPasswordVariable, true,
                account.Length == 0 ? HeadlessE2ePrerequisiteState.Missing : HeadlessE2ePrerequisiteState.Found, account.Length == 0 ? "Mangler" : "Testkontoen",
                "Hovedidentiteten. Passordet ligger bare i variabelgruppen."),
        };
        var used = Records().SelectMany(r => r.Draft.Steps).Select(st => st.Step.Identity).OfType<string>().Where(n => n != primaryName).Distinct(StringComparer.Ordinal).ToList();
        foreach (var name in s.Identities.Select(i => i.Name).Union(used, StringComparer.Ordinal))
        {
            var entry = s.Identities.FirstOrDefault(i => i.Name == name);
            var variable = E2eIdentities.PasswordVariable(name);
            if (entry is null || entry.Account.Length == 0)
            {
                list.Add(new(name, "", variable, false, HeadlessE2ePrerequisiteState.Missing, "Mangler",
                    $"En testflyt logger inn som «{name}». Skriv kontoen under System Settings › Azure DevOps › Pipelines, og legg passordet som hemmelig {variable} i variabelgruppen."));
                continue;
            }
            var proven = s.Runs.FirstOrDefault(r => r.Flows.Any(f => IdentityStepsOf(f.FlowId, name).Any(n =>
                f.Steps.Any(st => st.Number == n && st.Status is HeadlessE2eStatus.Bestatt or HeadlessE2eStatus.Feilet))));
            var blocked = s.Runs.FirstOrDefault()?.Flows.FirstOrDefault(f => f.Status == HeadlessE2eStatus.Blokkert && f.Message.Contains(variable, StringComparison.Ordinal));
            list.Add(blocked is not null
                ? new(name, entry.Account, variable, false, HeadlessE2ePrerequisiteState.Missing, "Mangler i pipelinen", blocked.Message)
                : proven is not null
                    ? new(name, entry.Account, variable, false, HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({Date(proven.RunStartedAt ?? proven.ImportedAt)})",
                        "Et steg logget inn som identiteten i pipelinen.")
                    : new(name, entry.Account, variable, false, HeadlessE2ePrerequisiteState.NotConfirmed, "Satt opp – ikke bekreftet",
                        $"Legg passordet som hemmelig {variable} i variabelgruppen. Første kjøring som bruker identiteten bekrefter den."));
        }
        return list;
    }

    private IEnumerable<int> IdentityStepsOf(string flowId, string identity) =>
        Records().FirstOrDefault(r => r.Draft.FlowId == flowId)?.Draft.ToFlow().Steps.Where(st => st.Identity == identity).Select(st => st.Number) ?? [];

    private static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    private static string Time(DateTimeOffset at) => at.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    // ── History ───────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private void AddHistory(IEnumerable<HeadlessE2eHistoryEvent> events)
    {
        var list = events.ToList();
        if (list.Count > 0) store.Update(s => s with { History = [.. list, .. s.History] });
    }

    private IReadOnlyList<HeadlessE2eSourceGroup> SourceGroups(HeadlessE2eState s)
    {
        var groups = new List<HeadlessE2eSourceGroup>();
        foreach (var group in Records().GroupBy(r => r.SeedId is not null ? "Seeded" : r.Origin.ToString()).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var text = group.Key == "Seeded" ? "Levert med BirkNext" : HeadlessE2eFlowRules.SourceText(group.First().Origin);
            groups.Add(new(group.Key, text, [.. group.Select(r =>
            {
                var state = HeadlessE2eFlowRules.State(r, OutdatedOf(r));
                var last = s.Runs.Select(run => run.Flows.FirstOrDefault(f => f.FlowId == r.Draft.FlowId)).FirstOrDefault(f => f is not null && f.Message != HeadlessE2eResultMapper.NotInFile);
                var history = s.History.Where(h => h.FlowId == r.Draft.FlowId).ToList();
                if (history.All(h => h.Kind != "Laget"))
                    history.Add(new(r.Draft.FlowId, r.CreatedAt, "Laget", r.SeedId is not null ? "Levert med BirkNext" : $"Laget ({HeadlessE2eFlowRules.SourceText(r.Origin)})"));
                return new HeadlessE2eFlowSummary(r.Draft.FlowId, r.Draft.Name, state, last?.Status, [.. history.OrderByDescending(h => h.At).Take(20)]);
            })]));
        }
        return groups;
    }

    public void ConfirmPipeline(bool created) => store.Update(s => s with { PipelineCreatedAt = created ? clock.GetUtcNow() : null });

    // ── Neste steg ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The one next action: setup → make a flow → approve → send → create the pipeline → import results.</summary>
    private HeadlessE2eNextStep NextStep(HeadlessE2eState s, IReadOnlyList<HeadlessE2ePrerequisite> prerequisites, HeadlessE2eAzureLinks links)
    {
        const int of = 6;
        var setup = prerequisites.FirstOrDefault(p => p.State == HeadlessE2ePrerequisiteState.Missing && p.Key is "git" or "account" or "environment" or "target" or "secret");
        if (setup is not null || s.Target is null || TestAccount(s).Length == 0)
            return new("setup", "Fullfør oppsettet", setup is not null ? $"{setup.Title}: {setup.StateText}. {setup.Detail}" : "Velg et aktivt QA-miljø i Target Environments og testkontoen under System Settings › Azure DevOps › Pipelines.",
                setup?.FixText ?? HeadlessE2ePrerequisites.TargetEnvironmentsText, setup?.FixHref ?? TargetEnvironmentsHref, 1, of);
        var records = Records();
        if (records.Count == 0)
            return new("flow", "Lag en testflyt", "Det finnes ingen testflyter. Lag en fra en testplan, fra lagrede kall, fra kode eller for hånd.", "Åpne Testflyter", FlowsHref, 2, of);
        var states = records.Select(r => (r, state: HeadlessE2eFlowRules.State(r, OutdatedOf(r)))).ToList();
        if (states.All(x => x.state != HeadlessE2eFlowState.Godkjent))
        {
            var first = states.First();
            return new("approve", "Godkjenn en testflyt", $"Ingen testflyt er godkjent. Se over «{first.r.Draft.Name}» og godkjenn den.", "Åpne Testflyter", FlowsHref, 3, of);
        }
        var approvedAt = states.Where(x => x.state == HeadlessE2eFlowState.Godkjent).Max(x => x.r.ApprovedAt ?? x.r.UpdatedAt);
        if (s.LastSend is null || approvedAt > s.LastSend.SentAt)
            return new("send", "Generer og send", "Godkjente testflyter er ikke sendt til repoet ennå. Generer, gå gjennom endringene og send.", "Åpne Generer og gjennomgå", ReviewHref, 4, of);
        if (s.PipelineCreatedAt is null && s.Runs.Count == 0)
            return new("pipeline", "Opprett pipelinen i Azure DevOps",
                $"Når pull requesten er godkjent: opprett pipelinen fra azure-pipelines.yml i {RepositoryName(s.RepositoryUrl)}, og gi den tilgang til variabelgruppen {s.VariableGroup}. Trykk så «Pipelinen er opprettet».",
                "Pipelinen er opprettet", "#pipeline", 5, of) { ExternalHref = links.NewPipeline, ExternalText = "Opprett pipeline i Azure DevOps" };
        var latest = s.Runs.FirstOrDefault();
        if (latest is null || latest.ImportedAt < s.LastSend.SentAt)
            return new("results", "Importer resultatene", "Last ned headless-e2e-trx fra siste pipelinekjøring og importer filen.", "Åpne Resultater", ResultsHref, 6, of)
            { ExternalHref = links.Pipelines, ExternalText = "Åpne pipelinene i Azure DevOps" };
        return new("done", "Følg med på resultatene", "Alt er gjort. Importer nye resultater når pipelinen har kjørt igjen.", "Åpne Resultater", ResultsHref, 6, of)
        { ExternalHref = links.Pipelines, ExternalText = "Åpne pipelinene i Azure DevOps" };
    }

    // ── Testflyter fra kode og for hånd ───────────────────────────────────────────────────────────────────────────────────────────

    private async Task<HeadlessE2eSourceCatalog.Catalog?> CatalogAsync(CancellationToken ct) =>
        latestSource is null || await latestSource(ct) is not { } snapshot ? null : HeadlessE2eSourceCatalog.From(snapshot);

    public async Task<HeadlessE2eSourceView> SourceAsync(CancellationToken ct)
    {
        var catalog = await CatalogAsync(ct);
        if (catalog is null || catalog.Operations.Count == 0)
            return new("Ingen operasjoner funnet. Importer M2LB under Prosjektkilder (Source Analysis) først; da kan testflyter foreslås fra koden.", catalog?.Snapshot, [], []);
        var refusals = catalog.Operations.ToDictionary(o => o.Id, HeadlessE2eCodeProposer.Refusal, StringComparer.Ordinal);
        return new(null, catalog.Snapshot,
            [.. catalog.Operations.Select(o => new HeadlessE2eSourceOperationView(o.Id, o.Title, o.Source, o.ApiArea, o.GraphQl ? "GraphQL" : "REST", refusals[o.Id],
                [.. o.Arguments.Select(a => $"{a.Name}: {a.Type}")], o.Origin))],
            [.. catalog.Pages.Select(p => new HeadlessE2eSourcePageView(p.Name, p.File, p.OperationIds, p.OperationIds.Count(id => refusals.GetValueOrDefault(id) is null),
                p.OperationIds.Count(id => refusals.GetValueOrDefault(id) is not null)))]);
    }

    /// <summary>A flow from code: a page's chain or chosen operations («Forslag fra kode»), or chosen operations by hand («Manuell»).</summary>
    public async Task<HeadlessE2eProposeResult> ProposeFromCodeAsync(HeadlessE2eCodeProposeRequest request, CancellationToken ct)
    {
        var name = (request.Name ?? "").Trim();
        if (name.Length is 0 or > 80) return new(false, "Gi testflyten et navn (høyst 80 tegn).", null, [], []);
        var records = Records();
        if (records.Any(r => HeadlessE2eGenerator.ClassName(r.Draft.Name) == HeadlessE2eGenerator.ClassName(name)))
            return new(false, $"En testflyt med navnet «{name}» (eller et som gir samme testnavn) finnes allerede. Velg et annet navn.", null, [], []);
        var catalog = await CatalogAsync(ct);
        if (catalog is null || catalog.Operations.Count == 0) return new(false, "Ingen operasjoner funnet. Importer M2LB under Prosjektkilder først.", null, [], []);
        var flowId = HeadlessE2eFlowRules.FlowId(name, records.Select(r => r.Draft.FlowId));
        var all = HeadlessE2eSavedCalls.Candidates(testData);
        // Ordinary inputs bind to real QA test children only; the «never exists» values are for negative steps (AddNegative).
        var candidates = all.Where(c => !c.Reference.StartsWith(NegativeValuesPrefix, StringComparison.Ordinal)).ToList();
        HeadlessE2eProposal proposal;
        if (request.PageName is { Length: > 0 } pageName)
        {
            if (catalog.Pages.FirstOrDefault(p => p.Name == pageName) is not { } page) return new(false, $"Siden «{pageName}» finnes ikke i den importerte koden.", null, [], []);
            proposal = HeadlessE2eCodeProposer.ProposePage(flowId, page, catalog.Operations, candidates);
        }
        else
        {
            var ids = (request.OperationIds ?? []).Distinct(StringComparer.Ordinal).ToList();
            if (ids.Count == 0) return new(false, "Velg minst én operasjon.", null, [], []);
            if (ids.Count > MaxCallsPerFlow) return new(false, $"En testflyt kan ha høyst {MaxCallsPerFlow} steg.", null, [], []);
            var ops = ids.Select(id => catalog.Operations.FirstOrDefault(o => o.Id == id)).ToList();
            if (ops.Any(o => o is null)) return new(false, "En av operasjonene finnes ikke lenger i den importerte koden. Last siden på nytt.", null, [], []);
            proposal = HeadlessE2eCodeProposer.ProposePage(flowId, new HeadlessE2eSourcePage(name, "valgt for hånd", ids), catalog.Operations, candidates);
        }
        var refused = proposal.Refused.Select(r => new HeadlessE2eRefusedCallView(r.CallId, r.Name, r.Reason)).ToList();
        if (proposal.Flow is null) return new(false, "Ingen av operasjonene kan være med i en testflyt som bare leser. Se årsakene under.", null, refused, proposal.Notes);
        var draft = proposal.Flow with { Name = name };
        var notes = proposal.Notes.ToList();
        if (request.AddNegative)
        {
            var negatives = all.Where(c => c.Reference.StartsWith(NegativeValuesPrefix, StringComparison.Ordinal)).ToList();
            foreach (var op in draft.Steps.Select(st => catalog.Operations.FirstOrDefault(o => o.Id == st.SourceKey)).OfType<HeadlessE2eSourceOperation>().ToList())
                if (HeadlessE2eCodeProposer.NegativeStep(op, negatives, out var input) is { } negative && input is not null)
                {
                    draft = draft with { Steps = [.. draft.Steps, negative], Inputs = draft.Inputs.Any(i => i.Key == input.Key) ? draft.Inputs : [.. draft.Inputs, input] };
                    break;
                }
            if (draft.Steps.All(st => st.Step.Expect is null)) notes.Add("Fant ingen operasjon med et argument som passer en negativ verdi i Test Data (negative-verdier).");
        }
        var origin = request.Manual ? HeadlessE2eFlowOrigin.Manual : HeadlessE2eFlowOrigin.SourceCode;
        var now = clock.GetUtcNow();
        var record = new HeadlessE2eFlowRecord { Draft = draft, Origin = origin, CreatedAt = now, UpdatedAt = now, Notes = notes };
        store.Update(s => s with { Flows = [.. s.Flows, record] });
        AddHistory([new(flowId, now, "Laget", request.Manual ? $"Laget for hånd fra {draft.Steps.Count} operasjon(er)" : $"{HeadlessE2eCodeProposer.ProposalText} ({catalog.Snapshot})")]);
        var message = $"{(request.Manual ? "Laget" : "Foreslått")} testflyt «{name}» med {draft.Steps.Count} steg" + (refused.Count > 0 ? $"; {refused.Count} operasjon(er) er ikke tatt med." : ".")
            + " Se over og godkjenn den.";
        return new(true, message, FlowView(flowId), refused, notes);
    }

    // ── Oppdater fra nyeste kall ──────────────────────────────────────────────────────────────────────────────────────────────

    public HeadlessE2eRefreshPreview RefreshPreview(string flowId)
    {
        var record = Records().FirstOrDefault(r => r.Draft.FlowId == flowId);
        if (record is null) return new(false, "Testflyten finnes ikke.", []);
        if (record.Protected) return new(false, "Testflyten er felles og kan ikke endres. Bruk «Lag kopi».", []);
        var calls = CallsOf(record.ProfileId);
        if (HeadlessE2eFlowRules.Outdated(record, calls) is null) return new(false, "Testflyten er ikke utdatert: ingen nyere lagret kall har en annen operasjon.", []);
        var steps = record.Draft.Steps.Select(step =>
        {
            var newer = HeadlessE2eFlowRules.Newest(step, calls);
            var old = OperationText(step.Step.Method, step.Step.Path, step.Step.Document);
            if (newer is null) return new HeadlessE2eRefreshStepDiff(step.Key, step.Step.Name, old, old, false);
            var mapped = HeadlessE2eSavedCalls.Map(newer);
            var changed = HeadlessE2eFlowProposer.Fingerprint(mapped) != step.SourceFingerprint;
            return new HeadlessE2eRefreshStepDiff(step.Key, step.Step.Name, old, OperationText(mapped.Method, mapped.PathTemplate, mapped.Document), changed);
        }).ToList();
        return new(true, $"{steps.Count(s => s.Changed)} steg har en endret operasjon. Se forskjellen før du oppdaterer; testflyten blir et Utkast som må godkjennes på nytt.", steps);
    }

    /// <summary>Takes the newest call of each changed step into the flow and makes it an «Utkast» with the change marked. Never approves.</summary>
    public HeadlessE2eFlowActionResult Refresh(string flowId)
    {
        var preview = RefreshPreview(flowId);
        if (!preview.CanRefresh) return new(false, preview.Message, FlowView(flowId), [preview.Message]);
        var record = Records().First(r => r.Draft.FlowId == flowId);
        var calls = CallsOf(record.ProfileId);
        var changed = preview.Steps.Where(s => s.Changed).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var draft = HeadlessE2eFlowRules.AcceptNewest(record.Draft, calls) with
        {
            Steps = [.. HeadlessE2eFlowRules.AcceptNewest(record.Draft, calls).Steps.Select(step =>
            {
                if (!changed.Contains(step.Key) || HeadlessE2eFlowRules.Newest(record.Draft.Steps.First(x => x.Key == step.Key), calls) is not { } newer) return step;
                var mapped = HeadlessE2eSavedCalls.Map(newer);
                return step.Step.Kind == E2eStepKind.GraphQl && mapped.Document is { Length: > 0 } document ? step with { Step = step.Step with { Document = document } } : step;
            })],
        };
        var now = clock.GetUtcNow();
        var names = string.Join(", ", preview.Steps.Where(s => s.Changed).Select(s => $"«{s.Name}»"));
        var note = $"Oppdatert fra nyeste kall {Time(now)}: {names} endret. Se over sjekkene og godkjenn på nytt.";
        store.Update(s => s with
        {
            Flows = [.. s.Flows.Select(f => f.Draft.FlowId == flowId ? f with { Draft = draft, ApprovedHash = null, UpdatedAt = now, Notes = [note, .. f.Notes] } : f)],
        });
        AddHistory([new(flowId, now, "Oppdatert", note)]);
        return new(true, "Oppdatert. Testflyten er et Utkast til du godkjenner den på nytt.", FlowView(flowId), []);
    }

    private static string OperationText(string method, string path, string? document) =>
        $"{method.ToUpperInvariant()} {path}" + (document is { Length: > 0 } d ? "\n" + HeadlessE2eGenerator.Lf(d).Trim() : "");

    // ── Sjekk oppsettet ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Local checks only: git, the Git Credential Manager sign-in when it can be read without asking, the repository address, Test Data, the variable names.</summary>
    public HeadlessE2eSetupCheck SetupCheck()
    {
        var s = store.Read();
        var git = gitInstallation();
        var links = Links(s.RepositoryUrl);
        var items = new List<HeadlessE2eCheckItem>
        {
            git.Found ? new("git", "Git på denne maskinen", HeadlessE2eCheckState.Ok, $"Git {git.Version} er funnet.")
                : new("git", "Git på denne maskinen", HeadlessE2eCheckState.Problem, "Git er ikke funnet.", "Installer Git for Windows med Git Credential Manager og start BirkNext på nytt.", "https://git-scm.com/download/win"),
            !git.CredentialManager ? new("gcm", "Git Credential Manager", HeadlessE2eCheckState.Problem, "Git Credential Manager er ikke funnet.", "Installer Git for Windows på nytt med Git Credential Manager.")
                : s.FirstPushAt is { } first && s.FirstPushRepository == s.RepositoryUrl
                    ? new("gcm", "Pålogging mot Azure DevOps (Git Credential Manager)", HeadlessE2eCheckState.Ok, $"Bekreftet: BirkNext sendte en gren {Date(first)}.")
                    : new("gcm", "Pålogging mot Azure DevOps (Git Credential Manager)", HeadlessE2eCheckState.Unknown,
                        "Kan ikke leses uten å spørre deg om pålogging. Den bekreftes første gang BirkNext sender en gren.",
                        "Klon repoet én gang med git i et terminalvindu, så husker Git Credential Manager påloggingen.", links.Repository),
            ValidRepository(s.RepositoryUrl)
                ? links.Repository is not null || IsLocalPath(s.RepositoryUrl)
                    ? new("repository", "Adressen til repoet", HeadlessE2eCheckState.Ok, $"{s.RepositoryUrl} har riktig form.")
                    : new("repository", "Adressen til repoet", HeadlessE2eCheckState.Unknown, "Adressen er ikke i Azure DevOps; BirkNext kan ikke lage lenker til pull request og pipeline.")
                : new("repository", "Adressen til repoet", HeadlessE2eCheckState.Problem, "Adressen er ikke en https-adresse til et git-repo (https://dev.azure.com/<org>/<prosjekt>/_git/<repo>).",
                    "Rett adressen under System Settings › Git Sources.", GitSourcesHref),
            TestAccount(s).Length > 0 ? new("account", "Testkontoen", HeadlessE2eCheckState.Ok, $"{TestAccount(s)} (bare navnet; passordet er i variabelgruppen).")
                : new("account", "Testkontoen", HeadlessE2eCheckState.Problem, "Ingen testkonto.", "Skriv testkontoen under System Settings › Azure DevOps › Pipelines.", PipelinesIdentitiesHref),
            s.Target is not null ? new("environment", "QA-miljøet", HeadlessE2eCheckState.Ok, $"{s.Target.Name} ({s.Target.ApiBaseUrl}).")
                : new("environment", "QA-miljøet", HeadlessE2eCheckState.Problem, "Ikke valgt.", "Velg et QA-miljø som aktivt i Target Environments.", TargetEnvironmentsHref),
        };
        var approved = Records().Where(r => HeadlessE2eFlowRules.State(r, OutdatedOf(r)) == HeadlessE2eFlowState.Godkjent).Select(r => r.Draft.ToFlow()).ToList();
        var (_, problems) = Inputs(approved);
        items.Add(problems.Count == 0
            ? new("testdata", "Test Data for godkjente testflyter", HeadlessE2eCheckState.Ok, approved.Count == 0 ? "Ingen godkjente testflyter ennå." : $"Alle innganger i {approved.Count} godkjente testflyt(er) har verdi.")
            : new("testdata", "Test Data for godkjente testflyter", HeadlessE2eCheckState.Problem, string.Join(" ", problems.Values.Distinct()), "Velg Test Data under Testflyter eller i Test Data.", FlowsHref));
        var variables = new List<string> { E2eIdentities.PrimaryPasswordVariable };
        variables.AddRange(IdentityViews(s).Where(i => !i.Primary).Select(i => i.PasswordVariable));
        if (Records().Any(r => r.Draft.Integration is not null)) variables.AddRange(HeadlessE2eGenerator.IntegrationVariables(new E2eTestDataFile { Inputs = new(StringComparer.Ordinal) }).Select(v => v.Name));
        items.Add(new("variables", $"Variabler i variabelgruppen {s.VariableGroup}", HeadlessE2eCheckState.Unknown,
            $"BirkNext ser ikke variabelgruppen. Den må ha: {string.Join(", ", variables.Distinct())}. Passord og hemmeligheter som hemmelige verdier.",
            "Åpne variabelgruppene i Azure DevOps og sjekk navnene.", links.VariableGroups));
        foreach (var identity in IdentityViews(s).Where(i => !i.Primary && i.State == HeadlessE2ePrerequisiteState.Missing))
            items.Add(new($"identity-{identity.Name}", $"Identiteten «{identity.Name}»", HeadlessE2eCheckState.Problem, identity.Detail, "Skriv kontoen under System Settings › Azure DevOps › Pipelines.", PipelinesIdentitiesHref));
        return new(items, clock.GetUtcNow());
    }

    private static bool IsLocalPath(string url) => !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    // ── Sjekk før «Godkjenn og send» ──────────────────────────────────────────────────────────────────────────────────────────

    public async Task<HeadlessE2eSendCheck> SendCheckAsync(string previewId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (writer.Prepared is not { } prepared || prepared.Id != previewId)
            return new(previewId, false, [new("preview", "Forhåndsvisningen", HeadlessE2eCheckState.Problem, "Forhåndsvisningen er ikke lenger den siste.", "Generer på nytt.", ReviewHref)], now);
        var items = new List<HeadlessE2eCheckItem>();
        var records = Records();
        var generated = prepared.Generated.Lock.Flows.Select(f => f.FlowId).ToList();
        var notApproved = generated.Where(id => records.FirstOrDefault(r => r.Draft.FlowId == id) is not { } r
            || HeadlessE2eFlowRules.State(r, OutdatedOf(r)) != HeadlessE2eFlowState.Godkjent).ToList();
        items.Add(notApproved.Count == 0
            ? new("approved", "Bare godkjente testflyter", HeadlessE2eCheckState.Ok, $"{generated.Count} testflyt(er), alle godkjent slik de er.")
            : new("approved", "Bare godkjente testflyter", HeadlessE2eCheckState.Problem, $"Ikke godkjent (eller endret etterpå): {string.Join(", ", notApproved)}.", "Godkjenn testflytene og generer på nytt.", FlowsHref));
        var approved = records.Where(r => generated.Contains(r.Draft.FlowId)).Select(r => r.Draft.ToFlow()).ToList();
        var (_, inputProblems) = Inputs(approved);
        items.Add(inputProblems.Count == 0
            ? new("testdata", "Test Data er bundet", HeadlessE2eCheckState.Ok, "Alle innganger har en verdi fra Test Data.")
            : new("testdata", "Test Data er bundet", HeadlessE2eCheckState.Problem, string.Join(" ", inputProblems.Values.Distinct()), "Velg Test Data under Testflyter.", FlowsHref));
        var testDataFile = prepared.Generated.Files.TryGetValue(HeadlessE2eGenerator.TestDataFile, out var json) ? E2eTestDataFile.Parse(json) : new E2eTestDataFile();
        var findings = HeadlessE2eSecretScan.Scan(prepared.Generated.Files, HeadlessE2eSecretScan.TestAccounts(testDataFile));
        items.Add(findings.Count == 0
            ? new("secrets", "Ingen hemmeligheter eller personidentifikatorer", HeadlessE2eCheckState.Ok, $"{prepared.Generated.Files.Count} filer sjekket: ingen token, passord, fødselsnummer eller fremmed e-post.")
            : new("secrets", "Ingen hemmeligheter eller personidentifikatorer", HeadlessE2eCheckState.Problem,
                string.Join(" ", findings.Take(5).Select(f => $"{f.File} linje {f.Line}: {f.Kind}.")) + (findings.Count > 5 ? $" Og {findings.Count - 5} til." : ""),
                "Fjern verdien fra testflyten (bruk Test Data) og generer på nytt.", FlowsHref));
        var lockProblems = LockProblems(prepared.Generated);
        items.Add(lockProblems.Count == 0
            ? new("lock", "Låsefilen stemmer", HeadlessE2eCheckState.Ok, "birknext.lock.json har riktig hash for hver fil og hver testflyt.")
            : new("lock", "Låsefilen stemmer", HeadlessE2eCheckState.Problem, string.Join(" ", lockProblems), "Generer på nytt.", ReviewHref));
        if (compiler is null)
            items.Add(new("compile", "De genererte testene kompilerer", HeadlessE2eCheckState.Unknown, "Kompileringen er ikke tilgjengelig i denne BirkNext."));
        else
        {
            var (ok, text) = await compiler.CompileAsync(prepared.Generated.Files, RepositoryName(prepared.RepositoryUrl), ct);
            items.Add(ok ? new("compile", "De genererte testene kompilerer", HeadlessE2eCheckState.Ok, text)
                : HeadlessE2eDotnetCompiler.IsMachineProblem(text)
                    ? new("compile", "De genererte testene kompilerer", HeadlessE2eCheckState.Problem, text, "Rett det på denne maskinen og trykk «Sjekk før sending» igjen. Testflytene trenger ingen endring.")
                    : new("compile", "De genererte testene kompilerer", HeadlessE2eCheckState.Problem, text, "Rett testflyten (dokumentet eller sjekkene) og generer på nytt.", FlowsHref));
        }
        var passed = items.All(i => i.State == HeadlessE2eCheckState.Ok || (i.Key == "compile" && compiler is null));
        writer.CheckedPreviewId = passed ? previewId : null;
        return new(previewId, passed, items, now);
    }

    private static List<string> LockProblems(HeadlessE2eGeneratedRepository generated)
    {
        var problems = new List<string>();
        if (!generated.Files.TryGetValue(HeadlessE2eLock.FileName, out var text)) return ["birknext.lock.json mangler."];
        var parsed = HeadlessE2eLock.Parse(text);
        if (parsed is null) return ["birknext.lock.json kan ikke leses."];
        foreach (var (path, hash) in parsed.Files.Concat(parsed.Library.Files))
            if (!generated.Files.TryGetValue(path, out var content)) problems.Add($"{path} står i låsefilen, men finnes ikke.");
            else if (HeadlessE2eLock.Hash(content) != hash) problems.Add($"{path} har en annen hash enn i låsefilen.");
        foreach (var flow in parsed.Flows)
            if (!generated.Files.ContainsKey(flow.File)) problems.Add($"Testflyten {flow.FlowId} peker på {flow.File}, som ikke finnes.");
        foreach (var path in generated.Files.Keys.Where(p => p != HeadlessE2eLock.FileName && !parsed.Files.ContainsKey(p) && !parsed.Library.Files.ContainsKey(p)))
            problems.Add($"{path} mangler i låsefilen.");
        return problems;
    }

    /// <summary>«Godkjenn og send»: refused until the check passed for exactly this preview; records the send in each sent flow's history.</summary>
    public async Task<HeadlessE2eSendResult> SendCheckedAsync(HeadlessE2eSendRequest request, CancellationToken ct)
    {
        var links = Links(store.Read().RepositoryUrl);
        if (writer.CheckedPreviewId != request.PreviewId)
            return new() { Message = "Kjør «Sjekk før sending» for denne forhåndsvisningen først. Sending er stengt til alle punktene er grønne.", FixText = "Kjør sjekken under forhåndsvisningen.", FixHref = ReviewHref };
        var flows = writer.Prepared?.Flows.Where(f => f.Kind != HeadlessE2eChangeKind.Unchanged).Select(f => f.FlowId).ToList() ?? [];
        var result = await writer.SendAsync(request, ct);
        if (!result.Sent)
        {
            var (text, href) = Fix(result.Message, links);
            return result with { FixText = text, FixHref = href };
        }
        writer.CheckedPreviewId = null;
        AddHistory(flows.Select(id => new HeadlessE2eHistoryEvent(id, result.SentAt ?? clock.GetUtcNow(), "Sendt",
            $"Sendt til grenen {result.Branch} (godkjent av {request.ApprovedBy.Trim()})", result.PullRequestCreateUrl)));
        return result;
    }
}
