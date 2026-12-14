using System.Reflection;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Services.TestData;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestEvidence;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E (phase 1, proof of concept): settings («Oppsett»), the shipped flows («Flyter», read), generation and review with
/// «Godkjenn og send» («Generer og gjennomgå»), TRX import from a file («Resultater») and the overview with the prerequisites in plain Norwegian.
/// Reuses Test Data (inputs → testdata/qa.json), the TRX import (TestExecutionImportService), Git Sources' git detection, the unattended login's
/// test identity and the production rule. Calls no environment: the tests run in M2lbE2eTests' own pipeline.
/// </summary>
/// <remarks>
/// Phase 2 (2026-12-14): flows from attended work. The tester picks saved real calls (AQR › Real calls of the QA environment chosen on Oppsett) and
/// gets a proposed flow (<see cref="HeadlessE2eFlowProposer"/>); flows are stored with their source and approval, edited (rename, reorder or remove
/// steps, checks on/off, Test Data per input), approved («Godkjenn flyt») and only approved flows are generated. A flow is «Utdatert» when a
/// newer saved call of one of its requests has another operation. «Barneprofil» is a seeded flow (<see cref="HeadlessE2eFlowSeeds"/>).
/// </remarks>
public sealed class HeadlessE2eService(HeadlessE2eStore store, HeadlessE2eRepositoryWriter writer, AuthoredTestDataStore testData,
    Func<string?> unattendedTestIdentity, Func<HeadlessE2eGitInstallation> gitInstallation, TimeProvider clock, SavedCallStore? savedCalls = null)
{
    private static readonly Regex TestDataReference = new(@"^\{testdata:(?<alias>[^/{}]+)/(?<row>[^/{}]+)/(?<field>[^/{}]+)\}$", RegexOptions.CultureInvariant);
    public const int MaxCallsPerFlow = 20;

    /// <summary>Every stored flow (the shipped ones are added first, once).</summary>
    public IReadOnlyList<HeadlessE2eFlowRecord> Records()
    {
        HeadlessE2eFlowSeeds.Ensure(store, clock.GetUtcNow());
        return store.Read().Flows;
    }

    /// <summary>Every flow as the runtime model (for results: each one is mapped, approved or not).</summary>
    public IReadOnlyList<E2eFlow> Flows => [.. Records().Select(r => r.Draft.ToFlow())];

    private IReadOnlyList<SavedCall> CallsOf(string? profileId) => savedCalls is null || profileId is null ? [] : savedCalls.For(profileId);

    public static string BirkNextVersion { get; } =
        (typeof(HeadlessE2eService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    // ── Oppsett ───────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public HeadlessE2eSettingsView Settings()
    {
        var s = store.Read();
        var git = gitInstallation();
        return new HeadlessE2eSettingsView
        {
            RepositoryUrl = s.RepositoryUrl, RepositoryName = RepositoryName(s.RepositoryUrl), TargetBranch = s.TargetBranch, VariableGroup = s.VariableGroup,
            TestAccount = s.TestAccount, TestAccountFromUnattendedLogin = unattendedTestIdentity(), Target = s.Target, ReadOnlyLocked = true,
            RoleConfirmedByUser = s.RoleConfirmedByUser, WorkingFolder = store.WorkingFolder, GitVersion = git.Version, CredentialManagerFound = git.CredentialManager,
        };
    }

    public (HeadlessE2eSettingsView? Settings, IReadOnlyList<string> Errors) SaveSettings(HeadlessE2eSettingsUpdate update)
    {
        var errors = new List<string>();
        var url = (update.RepositoryUrl ?? "").Trim();
        if (!ValidRepository(url)) errors.Add("Repo-adressen må være en Azure DevOps-adresse (https://dev.azure.com/<organisasjon>/<prosjekt>/_git/<repo>) eller en lokal mappe for test.");
        var branch = (update.TargetBranch ?? "").Trim();
        if (!Regex.IsMatch(branch, "^[A-Za-z0-9][A-Za-z0-9/_.-]*$") || branch.StartsWith(HeadlessE2eNames.BranchPrefix, StringComparison.Ordinal)) errors.Add("Målgrenen har et ugyldig navn.");
        var group = (update.VariableGroup ?? "").Trim();
        if (!Regex.IsMatch(group, "^[A-Za-z0-9][A-Za-z0-9 _.-]{0,99}$")) errors.Add("Navnet på variabelgruppen kan bare ha bokstaver, tall, mellomrom, punktum, bindestrek og understrek.");
        var account = (update.TestAccount ?? "").Trim();
        if (account.Length > 0 && !Regex.IsMatch(account, E2eMasking.EmailPatternText + "$")) errors.Add("Testkontoen må være en adresse (for eksempel testbruker01@…). Passordet legges aldri inn her.");
        if (update.Target is { } t)
        {
            var safety = E2eProductionGuard.Evaluate(t.Type, false, [t.FrontendUrl, t.ApiBaseUrl]);
            if (!safety.Allowed) errors.Add($"Miljøet «{t.Name}» kan ikke brukes: {safety.Reason}");
            if (!Uri.TryCreate(t.FrontendUrl, UriKind.Absolute, out _) || !Uri.TryCreate(t.ApiBaseUrl, UriKind.Absolute, out _)) errors.Add($"Miljøet «{t.Name}» mangler frontend- eller API-adresse.");
        }
        if (errors.Count > 0) return (null, errors);
        store.Update(s => s with { RepositoryUrl = url, TargetBranch = branch, VariableGroup = group, TestAccount = account, Target = update.Target, RoleConfirmedByUser = update.RoleConfirmedByUser });
        return (Settings(), []);
    }

    public static bool ValidRepository(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            if (uri.IsFile) return Path.IsPathRooted(uri.LocalPath);
            return uri.Scheme == Uri.UriSchemeHttps && (uri.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase))
                && uri.AbsolutePath.Contains("/_git/", StringComparison.Ordinal) && string.IsNullOrEmpty(uri.UserInfo);
        }
        return Path.IsPathRooted(url);
    }

    public static string RepositoryName(string url)
    {
        var trimmed = url.Trim().TrimEnd('/', '\\');
        var name = trimmed[(Math.Max(trimmed.LastIndexOf('/'), trimmed.LastIndexOf('\\')) + 1)..];
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9_.-]*$") ? name : HeadlessE2eNames.DefaultRepositoryName;
    }

    private string TestAccount(HeadlessE2eState s) => s.TestAccount is { Length: > 0 } a ? a : unattendedTestIdentity() ?? "";

    // ── Flyter ────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public IReadOnlyList<HeadlessE2eFlowView> FlowViews()
    {
        var records = Records();
        var runs = store.Read().Runs;
        return [.. records.Select(r => View(r, runs))];
    }

    public HeadlessE2eFlowView? FlowView(string flowId) => Records().FirstOrDefault(r => r.Draft.FlowId == flowId) is { } r ? View(r, store.Read().Runs) : null;

    private HeadlessE2eFlowView View(HeadlessE2eFlowRecord record, IReadOnlyList<HeadlessE2eRunView> runs)
    {
        var flow = record.Draft.ToFlow();
        var (data, inputProblems) = Inputs([flow]);
        var outdated = HeadlessE2eFlowRules.Outdated(record, CallsOf(record.ProfileId));
        var state = HeadlessE2eFlowRules.State(record, outdated);
        var problems = Problems(record, flow, data, inputProblems);
        var last = runs.Select(run => (run, result: run.Flows.FirstOrDefault(f => f.FlowId == flow.FlowId)))
            .FirstOrDefault(x => x.result is not null && x.result.Message != HeadlessE2eResultMapper.NotInFile);
        var calls = CallsOf(record.ProfileId);
        return new HeadlessE2eFlowView(flow.FlowId, flow.Name, flow.Description, flow.RequiredRole,
            flow.Classification == E2eClassification.ReadOnly ? "Leser bare" : "Endrer data",
            record.ApprovedBy is { } by && state != HeadlessE2eFlowState.Utkast ? by : "Ikke godkjent",
            [.. record.Draft.Inputs.Where(i => flow.Inputs.Any(f => f.Key == i.Key))
                .Select(i => new HeadlessE2eInputView(i.Key, i.Description, i.TestDataReference, data.GetValueOrDefault(i.Key)?.Value, inputProblems.GetValueOrDefault(i.Key)))],
            [.. record.Draft.Steps.Select((d, n) => StepView(flow.Steps[n], d, calls))],
            [.. (flow.NotCovered ?? []).Select(n => new HeadlessE2eNotCoveredView(n.Number, n.Name, n.Reason))],
            problems)
        {
            Source = record.Origin.ToString(), SourceText = HeadlessE2eFlowRules.SourceText(record.Origin), State = state,
            StateReason = HeadlessE2eFlowRules.StateReason(record, state, outdated), Seeded = record.SeedId is not null, ApprovedAt = record.ApprovedAt,
            ApproveBlockedReason = problems.Count > 0 ? "Rett det som står under «Kan ikke godkjennes ennå» først."
                : state == HeadlessE2eFlowState.Godkjent ? "Flyten er allerede godkjent slik den er." : null,
            Variables = HeadlessE2eFlowRules.Variables(flow), Notes = record.Notes,
            LastResult = last.result?.Status, LastResultCause = last.result?.Cause, LastResultAt = last.result is null ? null : last.run.RunStartedAt ?? last.run.ImportedAt,
        };
    }

    private static HeadlessE2eStepView StepView(E2eStep s, HeadlessE2eDraftStep d, IReadOnlyList<SavedCall> calls) =>
        new(s.Number, s.Name, s.ApiArea, s.Kind == E2eStepKind.GraphQl ? "GraphQL" : "REST", s.Method, s.Path, s.OperationName, s.Document, s.VariablesJson,
            [.. s.Captures.Select(c => $"{c.Name} fra {c.Path}")], [.. s.Checks.Select(c => c.Describe())], s.Origin)
        {
            Key = d.Key,
            CheckItems = [.. d.Checks.Select((c, i) => new HeadlessE2eCheckView(i, c.Check.Describe(), c.Check.Kind.ToString(), c.Enabled, c.Reason))],
            SourceCall = d.SourceCallId is null ? null
                : calls.FirstOrDefault(c => c.Id == d.SourceCallId) is { } call ? $"{call.Name} (lagret {call.SavedAt.ToLocalTime():dd.MM.yyyy HH:mm})"
                : "Det lagrede kallet er slettet; flyten har sin egen kopi av kallet",
        };

    /// <summary>What stops approval (and generation): the generator's own validation, an input without Test Data, and a missing role.</summary>
    private static List<string> Problems(HeadlessE2eFlowRecord record, E2eFlow flow, SortedDictionary<string, E2eInputValue> data, Dictionary<string, string> inputProblems)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(flow.RequiredRole)) problems.Add("Velg rollen testkontoen trenger i QA.");
        problems.AddRange(inputProblems.Values);
        problems.AddRange(HeadlessE2eGenerator.ValidateFlow(flow, new E2eTestDataFile { Inputs = data }).Where(p => !p.StartsWith("Testdata mangler", StringComparison.Ordinal) || inputProblems.Count == 0));
        return [.. problems.Distinct()];
    }

    /// <summary>The inputs of <paramref name="flows"/> read from Test Data (the tester's current version of each resource).</summary>
    private (SortedDictionary<string, E2eInputValue> Values, Dictionary<string, string> Problems) Inputs(IEnumerable<E2eFlow> flows)
    {
        var values = new SortedDictionary<string, E2eInputValue>(StringComparer.Ordinal);
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var input in flows.SelectMany(f => f.Inputs).DistinctBy(i => i.Key))
        {
            if (string.IsNullOrWhiteSpace(input.TestDataReference)) { problems[input.Key] = $"Velg Test Data for «{input.Key}» ({input.Description})."; continue; }
            if (TestDataReference.Match(input.TestDataReference) is not { Success: true } m) { problems[input.Key] = "Referansen til Test Data er ugyldig."; continue; }
            var (alias, row, field) = (m.Groups["alias"].Value, m.Groups["row"].Value, m.Groups["field"].Value);
            var resource = testData.Find(alias);
            var value = resource?.Current.Content.Rows.FirstOrDefault(r => r.Id == row)?.Values.FirstOrDefault(v => v.Name == field)?.Value;
            if (resource is null) problems[input.Key] = $"Test Data «{alias}» finnes ikke. Importer M2LB (Prosjektkilder) eller gjenopprett innebygde testdata.";
            else if (string.IsNullOrWhiteSpace(value)) problems[input.Key] = $"Test Data «{alias}» mangler {row} › {field}.";
            else values[input.Key] = new E2eInputValue(value.Trim(), $"Test Data {alias} › {row} › {field}");
        }
        return (values, problems);
    }

    // ── Flyter: lagrede kall → forslag, endre, godkjenne, slette ──────────────────────────────────────────────────────────────

    /// <summary>The saved real calls of the QA environment chosen on Oppsett (the app's own files left out), newest first.</summary>
    public HeadlessE2eSavedCallsView SavedCalls()
    {
        var target = store.Read().Target;
        if (target is null) return new(null, "Velg QA-miljøet under Oppsett. Flyter lages fra de lagrede kallene til det miljøet.", []);
        var calls = CallsOf(target.Id).Where(HeadlessE2eSavedCalls.Offered).Select(HeadlessE2eSavedCalls.View).ToList();
        return new(target.Name, calls.Count == 0 ? $"Ingen lagrede kall for {target.Name}. Lagre kall i API Quality Review › Real calls først (med verdier på)." : null, calls);
    }

    public HeadlessE2eProposeResult Propose(HeadlessE2eProposeRequest request)
    {
        var target = store.Read().Target;
        var name = (request.Name ?? "").Trim();
        if (target is null) return new(false, "Velg QA-miljøet under Oppsett først.", null, [], []);
        if (name.Length is 0 or > 80) return new(false, "Gi flyten et navn (høyst 80 tegn).", null, [], []);
        var ids = (request.CallIds ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) return new(false, "Velg minst ett lagret kall.", null, [], []);
        if (ids.Count > MaxCallsPerFlow) return new(false, $"En flyt kan ha høyst {MaxCallsPerFlow} steg.", null, [], []);
        var all = CallsOf(target.Id);
        var chosen = ids.Select(id => all.FirstOrDefault(c => c.Id == id)).ToList();
        if (chosen.Any(c => c is null)) return new(false, "Et av kallene finnes ikke lenger. Last siden på nytt.", null, [], []);

        var records = Records();
        var flowId = HeadlessE2eFlowRules.FlowId(name, records.Select(r => r.Draft.FlowId));
        if (records.Any(r => HeadlessE2eGenerator.ClassName(r.Draft.Name) == HeadlessE2eGenerator.ClassName(name)))
            return new(false, $"En flyt med navnet «{name}» (eller et som gir samme testnavn) finnes allerede. Velg et annet navn.", null, [], []);
        var proposal = HeadlessE2eFlowProposer.Propose(flowId, name, [.. chosen.Select(c => HeadlessE2eSavedCalls.Map(c!))], HeadlessE2eSavedCalls.Candidates(testData));
        var refused = proposal.Refused.Select(r => new HeadlessE2eRefusedCallView(r.CallId, r.Name, r.Reason)).ToList();
        if (proposal.Flow is null) return new(false, "Ingen av kallene kan være med i en flyt som bare leser. Se årsakene under.", null, refused, proposal.Notes);

        var now = clock.GetUtcNow();
        var record = new HeadlessE2eFlowRecord
        {
            Draft = proposal.Flow, Origin = HeadlessE2eFlowOrigin.SavedCalls, ProfileId = target.Id, CreatedAt = now, UpdatedAt = now, Notes = [.. proposal.Notes],
        };
        store.Update(s => s with { Flows = [.. s.Flows, record] });
        var message = $"Foreslått flyt «{name}» med {proposal.Flow.Steps.Count} steg" + (refused.Count > 0 ? $"; {refused.Count} kall er ikke tatt med." : ".") + " Se over og godkjenn den.";
        return new(true, message, FlowView(flowId), refused, proposal.Notes);
    }

    public HeadlessE2eFlowActionResult Edit(string flowId, HeadlessE2eFlowEdit edit)
    {
        var record = Records().FirstOrDefault(r => r.Draft.FlowId == flowId);
        if (record is null) return new(false, "Flyten finnes ikke.", null, []);
        var errors = new List<string>();
        var name = (edit.Name ?? "").Trim();
        if (name.Length is 0 or > 80) errors.Add("Gi flyten et navn (høyst 80 tegn).");
        else if (Records().Any(r => r.Draft.FlowId != flowId && HeadlessE2eGenerator.ClassName(r.Draft.Name) == HeadlessE2eGenerator.ClassName(name)))
            errors.Add($"En annen flyt har et navn som gir samme testnavn som «{name}».");
        var steps = new List<HeadlessE2eDraftStep>();
        foreach (var e in edit.Steps ?? [])
        {
            var step = record.Draft.Steps.FirstOrDefault(s => s.Key == e.Key);
            if (step is null || steps.Any(s => s.Key == e.Key)) { errors.Add("Stegene stemmer ikke med flyten. Last siden på nytt."); break; }
            if ((e.Checks ?? []).Count != step.Checks.Count) { errors.Add($"Sjekkene i steget «{step.Step.Name}» stemmer ikke med flyten. Last siden på nytt."); break; }
            var stepName = (e.Name ?? "").Trim();
            steps.Add(step with
            {
                Step = step.Step with { Name = stepName.Length > 0 ? stepName : step.Step.Name },
                Checks = [.. step.Checks.Select((c, i) => c with { Enabled = e.Checks![i] })],
            });
        }
        if (steps.Count == 0 && errors.Count == 0) errors.Add("En flyt må ha minst ett steg. Slett flyten i stedet.");
        var inputs = record.Draft.Inputs.ToList();
        foreach (var binding in edit.Inputs ?? [])
        {
            var i = inputs.FindIndex(x => x.Key == binding.Key);
            if (i < 0) { errors.Add($"Inngangen «{binding.Key}» finnes ikke i flyten."); continue; }
            var reference = (binding.Reference ?? "").Trim();
            if (reference == inputs[i].TestDataReference) continue;
            if (HeadlessE2eSavedCalls.Candidates(testData).FirstOrDefault(c => c.Reference == reference) is not { } option)
            { errors.Add($"Velg en verdi fra Test Data for «{binding.Key}»."); continue; }
            inputs[i] = inputs[i] with { TestDataReference = reference, Description = option.Description };
        }
        if (errors.Count > 0) return new(false, "Endringene er ikke lagret.", null, errors);
        var draft = record.Draft with { Name = name, Description = (edit.Description ?? "").Trim(), RequiredRole = (edit.RequiredRole ?? "").Trim(), Steps = steps, Inputs = inputs };
        store.Update(s => s with { Flows = [.. s.Flows.Select(f => f.Draft.FlowId == flowId ? f with { Draft = draft, UpdatedAt = clock.GetUtcNow() } : f)] });
        var view = FlowView(flowId)!;
        return new(true, view.State == HeadlessE2eFlowState.Godkjent ? "Lagret. Flyten er fortsatt godkjent." : "Lagret. Godkjenn flyten for å generere den.", view, []);
    }

    public HeadlessE2eFlowActionResult Approve(string flowId, HeadlessE2eApproveRequest request)
    {
        var record = Records().FirstOrDefault(r => r.Draft.FlowId == flowId);
        if (record is null) return new(false, "Flyten finnes ikke.", null, []);
        var by = (request.ApprovedBy ?? "").Trim();
        if (by.Length is 0 or > 80) return new(false, "Skriv hvem som godkjenner.", FlowView(flowId), ["Skriv hvem som godkjenner."]);
        var view = FlowView(flowId)!;
        if (view.Problems.Count > 0) return new(false, "Flyten kan ikke godkjennes ennå.", view, view.Problems);
        var draft = view.State == HeadlessE2eFlowState.Utdatert ? HeadlessE2eFlowRules.AcceptNewest(record.Draft, CallsOf(record.ProfileId)) : record.Draft;
        var now = clock.GetUtcNow();
        store.Update(s => s with
        {
            Flows = [.. s.Flows.Select(f => f.Draft.FlowId == flowId ? f with { Draft = draft, ApprovedBy = by, ApprovedAt = now, ApprovedHash = draft.ContentHash(), UpdatedAt = now } : f)],
        });
        return new(true, $"«{view.Name}» er godkjent og genereres neste gang du bruker «Generer og gjennomgå».", FlowView(flowId), []);
    }

    /// <summary>Deletes a flow. A shipped flow stays deleted until «Gjenopprett manglende» (the seeding rule).</summary>
    public bool Delete(string flowId)
    {
        if (Records().All(r => r.Draft.FlowId != flowId)) return false;
        store.Update(s => s with { Flows = [.. s.Flows.Where(f => f.Draft.FlowId != flowId)] });
        return true;
    }

    /// <summary>The Test Data values an input can read (synthetic QA data, e.g. B022-0059).</summary>
    public IReadOnlyList<HeadlessE2eTestDataOption> TestDataOptions() =>
        [.. HeadlessE2eSavedCalls.Candidates(testData).Select(c => new HeadlessE2eTestDataOption(c.Reference, c.Description.Replace("Test Data ", ""), c.Value))];

    // ── Generer og gjennomgå ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What blocks generation now, in plain Norwegian (empty = ready to generate).</summary>
    public IReadOnlyList<string> GenerationProblems() => BuildInput(out var problems) is null ? problems : [];

    private HeadlessE2eGeneratorInput? BuildInput(out List<string> problems)
    {
        problems = [];
        var records = Records();
        var s = store.Read();
        var approved = records.Where(r => HeadlessE2eFlowRules.State(r, HeadlessE2eFlowRules.Outdated(r, CallsOf(r.ProfileId))) == HeadlessE2eFlowState.Godkjent)
            .Select(r => r.Draft.ToFlow()).ToList();
        var (values, inputProblems) = Inputs(approved);
        problems.AddRange(inputProblems.Values);
        var account = TestAccount(s);
        if (account.Length == 0) problems.Add("Testkontoen mangler. Skriv den under Oppsett, eller sett opp uinnlogget pålogging i Target Environments.");
        if (s.Target is null) problems.Add("Velg QA-miljøet under Oppsett (fra Target Environments).");
        if (problems.Count > 0) return null;
        var data = new E2eTestDataFile
        {
            Environments = new(StringComparer.Ordinal) { [EnvironmentKey(s.Target!)] = new(s.Target!.Name, s.Target.Type, s.Target.FrontendUrl.Trim(), s.Target.ApiBaseUrl.Trim(), account) },
            Inputs = values,
        };
        var input = new HeadlessE2eGeneratorInput(approved, data, new HeadlessE2eGeneratorSettings(RepositoryName(s.RepositoryUrl), s.TargetBranch, BirkNextVersion, s.VariableGroup));
        problems.AddRange(HeadlessE2eGenerator.Validate(input).Select(r => r.FlowId is null ? r.Text : $"{r.FlowId}: {r.Text}"));
        return problems.Count > 0 ? null : input;
    }

    /// <summary>«qa» for a QA Target Environment, «test»/«dev»/«local» for the others — the key E2E_ENVIRONMENT selects.</summary>
    public static string EnvironmentKey(HeadlessE2eTargetInput target) => target.Type.Trim().ToLowerInvariant() switch
    {
        "qa" => "qa",
        "test" => "test",
        "development" => "dev",
        _ => "local",
    };

    public async Task<HeadlessE2ePrepareResult> PrepareAsync(CancellationToken ct)
    {
        var input = BuildInput(out var problems);
        if (input is null) return new() { State = HeadlessE2ePrepareState.Refused, Message = "BirkNext kan ikke generere ennå.", Refusals = problems };
        var s = store.Read();
        var (prepared, diffs, problem) = await writer.PrepareAsync(s.RepositoryUrl, s.TargetBranch, input, ct);
        if (prepared is null) return new() { State = HeadlessE2ePrepareState.Failed, Message = problem ?? "Kunne ikke forberede repoet." };
        var changed = prepared.Flows.Count(f => f.Kind != HeadlessE2eChangeKind.Unchanged);
        var nothing = diffs.Count == 0;
        return new()
        {
            PreviewId = nothing ? null : prepared.Id, State = nothing ? HeadlessE2ePrepareState.NothingToSend : HeadlessE2ePrepareState.Ready,
            Message = nothing ? "Ingen endringer: repoet har allerede det BirkNext ville skrive." : $"{diffs.Count} fil(er) endres; {changed} flyt(er) er lagt til eller endret.",
            Drift = [.. prepared.Drift.Select(d => new HeadlessE2eDriftView(d.Path, d.Text, d.InLibrary))],
            Flows = [.. prepared.Flows.Select(f => new HeadlessE2eFlowChangeView(f.FlowId, f.Name, f.Text))],
            Files = diffs, Branch = prepared.Branch, UpdatesOpenBranch = prepared.UpdatesOpenBranch,
            PullRequestTitle = HeadlessE2eChanges.PullRequestTitle(changed, BirkNextVersion),
            PullRequestDescription = HeadlessE2eChanges.PullRequestDescription(prepared.Flows, prepared.Generated.Lock, prepared.Drift, prepared.Files, "(den som godkjenner)"),
            PreparedAt = clock.GetUtcNow(), NotGenerated = NotGenerated(),
        };
    }

    /// <summary>The flows that are not generated, and why: only approved flows that are not outdated are written to the repository.</summary>
    public IReadOnlyList<string> NotGenerated() =>
        [.. Records().Select(r => (r, outdated: HeadlessE2eFlowRules.Outdated(r, CallsOf(r.ProfileId))))
            .Select(x => (x.r, state: HeadlessE2eFlowRules.State(x.r, x.outdated)))
            .Where(x => x.state != HeadlessE2eFlowState.Godkjent)
            .Select(x => $"{x.r.Draft.Name}: {(x.state == HeadlessE2eFlowState.Utdatert ? "Utdatert" : "Utkast")} – godkjenn flyten under Flyter for å generere den.")];

    public Task<HeadlessE2eSendResult> SendAsync(HeadlessE2eSendRequest request, CancellationToken ct) => writer.SendAsync(request, ct);

    // ── Resultater ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<HeadlessE2eImportResult> ImportAsync(HeadlessE2eImportRequest request, TestExecutionImportService import, CancellationToken ct)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(request.ContentBase64 ?? ""); }
        catch (FormatException) { return new(false, "Filen kunne ikke leses.", null); }
        if (!(request.FileName ?? "").EndsWith(".trx", StringComparison.OrdinalIgnoreCase)) return new(false, "Velg en .trx-fil (artefaktet headless-e2e-trx fra pipelinen).", null);
        var preview = await import.PreviewAsync(request.FileName!, bytes, new TestResultImportContext(null, null, false, null, null, null), ct);
        if (preview.Status != TestResultImportStatus.Valid) return new(false, $"Filen ble ikke importert: {preview.Error}", null);
        var run = HeadlessE2eResultMapper.Map(preview, Flows, RepositoryName(store.Read().RepositoryUrl), clock.GetUtcNow(), HeadlessE2eResultMapper.TrxTextMessages(bytes));
        store.Update(s => s with { Runs = [run, .. s.Runs] });
        return new(true, $"Importert: {run.Flows.Count(f => f.Status != HeadlessE2eStatus.IkkeKjort || f.Message != HeadlessE2eResultMapper.NotInFile)} flyt(er) fra {run.FileName}.", run);
    }

    public IReadOnlyList<HeadlessE2eRunView> Runs() => store.Read().Runs;

    // ── Oversikt ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public HeadlessE2eOverview Overview()
    {
        var s = store.Read();
        var latest = s.Runs.FirstOrDefault();
        return new HeadlessE2eOverview
        {
            Prerequisites = HeadlessE2ePrerequisites.Build(s, gitInstallation(), TestAccount(s)),
            Flows = latest?.Flows ?? [.. Flows.Select(f => new HeadlessE2eFlowResultView(f.FlowId, f.Name, HeadlessE2eStatus.IkkeKjort, null, "Ingen resultater importert ennå.", []))],
            LatestRun = latest, LastSend = s.LastSend, PreviewWaiting = writer.Prepared is not null, GenerationProblems = GenerationProblems(), BirkNextVersion = BirkNextVersion,
        };
    }
}

/// <summary>git on this machine, from Git Sources' detection: its version and whether Git Credential Manager is the credential helper.</summary>
public sealed record HeadlessE2eGitInstallation(bool Found, string? Version, bool CredentialManager)
{
    public static HeadlessE2eGitInstallation Of(BirkNext.Api.Services.GitSources.GitInstallation git) =>
        new(git.Found, git.Version, git.CredentialHelpers.Any(h => h.Contains("manager", StringComparison.OrdinalIgnoreCase)));
}

/// <summary>
/// The prerequisites on «Oversikt» and «Oppsett» (design section 12), in plain Norwegian. Never greener than the facts: a user's word is
/// «Bekreftet av bruker (manuelt)», only a successful push or an imported run verifies something, and a blocked run turns its prerequisite red.
/// </summary>
public static class HeadlessE2ePrerequisites
{
    public const string SetupHref = "/headless-e2e/setup";
    public const string ResultsHref = "/headless-e2e/results";

    public static IReadOnlyList<HeadlessE2ePrerequisite> Build(HeadlessE2eState s, HeadlessE2eGitInstallation git, string testAccount)
    {
        var list = new List<HeadlessE2ePrerequisite>();
        var runs = s.Runs;
        var latest = runs.FirstOrDefault();
        var flows = runs.SelectMany(r => r.Flows).ToList();
        var greenRun = runs.FirstOrDefault(r => r.Flows.Any(f => f.Status == HeadlessE2eStatus.Bestatt));
        bool SignInRan(HeadlessE2eRunView r) => r.Flows.Any(f => f.Steps.Any(st => st.Status is HeadlessE2eStatus.Bestatt or HeadlessE2eStatus.Feilet)
            || (f.Status == HeadlessE2eStatus.Blokkert && f.Cause is "Rolle" or "QA ikke tilgjengelig"));
        var signInRun = runs.FirstOrDefault(SignInRan);
        var latestBlocked = latest?.Flows.FirstOrDefault(f => f.Status == HeadlessE2eStatus.Blokkert);
        var name = RepositoryNameOf(s.RepositoryUrl);

        // 1. git on this machine (a local fact BirkNext can check itself).
        list.Add(!git.Found
            ? new("git", "Git på denne maskinen", HeadlessE2ePrerequisiteState.Missing, "Mangler", "BirkNext sender grenen med maskinens egen git.", "Installer Git for Windows (med Git Credential Manager) og start BirkNext på nytt.")
            : !git.CredentialManager && !IsLocal(s.RepositoryUrl)
                ? new("git", "Git og Git Credential Manager på denne maskinen", HeadlessE2ePrerequisiteState.Missing, "Git Credential Manager mangler",
                    $"Git {git.Version} er funnet, men ingen Git Credential Manager. Uten den kan ikke git logge inn mot Azure DevOps.", "Installer Git for Windows på nytt med Git Credential Manager.")
                : new("git", "Git og Git Credential Manager på denne maskinen", HeadlessE2ePrerequisiteState.Found, "Funnet", $"Git {git.Version}. Påloggingen er din vanlige (Git Credential Manager); BirkNext leser eller lagrer aldri passord eller token."));

        // 2. The repository and write access for branches.
        var confirmed = s.FirstPushAt is { } first && s.FirstPushRepository == s.RepositoryUrl;
        list.Add(confirmed
            ? new("repository", $"Repoet {name}: skrivetilgang for grener", HeadlessE2ePrerequisiteState.Verified, $"Bekreftet (første push {Date(s.FirstPushAt!.Value)})",
                "BirkNext har sendt en gren hit. main er beskyttet av repoet; BirkNext sender aldri dit.")
            : new("repository", $"Repoet {name}: skrivetilgang for grener", HeadlessE2ePrerequisiteState.NotConfirmed, "Opprettet – tilgang ikke bekreftet",
                "Repoet er opprettet i Azure DevOps. Tilgangen bekreftes første gang BirkNext sender en gren («Godkjenn og send»). Logg inn med git én gang på denne maskinen først.",
                "Åpne Oppsett", SetupHref));

        // 3. The test account's role for the test child.
        var roleBlocked = latest?.Flows.Any(f => f.Status == HeadlessE2eStatus.Blokkert && f.Cause == "Rolle") == true;
        list.Add(roleBlocked
            ? new("role", $"{AccountName(testAccount)} har rolle som kan lese B022-0059", HeadlessE2ePrerequisiteState.Missing, "Mangler (Blokkert: rolle i siste kjøring)",
                latest!.Flows.First(f => f.Cause == "Rolle").Message, "Be om rollen i QA, og kjør pipelinen igjen.")
            : greenRun is not null
                ? new("role", $"{AccountName(testAccount)} har rolle som kan lese B022-0059", HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({Date(greenRun.RunStartedAt ?? greenRun.ImportedAt)})", "En bestått flyt har lest barnet som testkontoen.")
                : s.RoleConfirmedByUser
                    ? new("role", $"{AccountName(testAccount)} har rolle som kan lese B022-0059", HeadlessE2ePrerequisiteState.UserConfirmed, "Bekreftet av bruker (manuelt)",
                        "Du har sagt at testkontoen ser testbarnet i QA. BirkNext har ikke sjekket det; den første grønne kjøringen i pipelinen bekrefter det.")
                    : new("role", $"{AccountName(testAccount)} har rolle som kan lese B022-0059", HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                        "Testkontoen trenger en rolle i QA som kan lese testbarnet (rolle og enhet).", "Åpne Oppsett", SetupHref));

        // 4. The variable group with the secret, and the pipeline's access to it.
        var secretMissing = latestBlocked is { Cause: "Innlogging" } b && b.Message.Contains(HeadlessE2eNames.PasswordVariable, StringComparison.Ordinal);
        var secretTitle = $"Variabelgruppe {s.VariableGroup} med hemmelig {HeadlessE2eNames.PasswordVariable} (Pipelines › Library), og pipelinen har tilgang til gruppen";
        list.Add(secretMissing
            ? new("secret", secretTitle, HeadlessE2ePrerequisiteState.Missing, "Mangler (siste kjøring fant ikke passordet)", latestBlocked!.Message, "Legg inn E2E_TEST_PASSWORD som hemmelig verdi i gruppen, og gi pipelinen tilgang.")
            : signInRun is not null
                ? new("secret", secretTitle, HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({Date(signInRun.RunStartedAt ?? signInRun.ImportedAt)})", "Påloggingen kjørte i pipelinen, så passordet ble lest.")
                : new("secret", secretTitle, HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                    "BirkNext kan ikke se Azure DevOps. Det bekreftes når en importert TRX viser at påloggingen kjørte.", "Åpne Resultater", ResultsHref));

        // 5. The hidden sign-in where the pipeline runs (Entra, Conditional Access).
        var signInBlocked = latestBlocked is { Cause: "Innlogging" } && !secretMissing;
        list.Add(signInBlocked
            ? new("sign-in", "Skjult pålogging som testkontoen virker der pipelinen kjører", HeadlessE2ePrerequisiteState.Missing, "Stoppet i siste kjøring", latestBlocked!.Message,
                "Les årsaken over. MFA og betinget tilgang avgjøres utenfor BirkNext.")
            : signInRun is not null
                ? new("sign-in", "Skjult pålogging som testkontoen virker der pipelinen kjører", HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({Date(signInRun.RunStartedAt ?? signInRun.ImportedAt)})", "Testkontoen logget inn uten at noen var til stede.")
                : new("sign-in", "Skjult pålogging som testkontoen virker der pipelinen kjører", HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                    "Entra kan stoppe en skjult pålogging der pipelinen kjører (betinget tilgang). Det vises første gang en TRX importeres."));

        // 6. The QA environment chosen on Oppsett.
        list.Add(s.Target is { } t
            ? new("environment", "QA-miljø for testene", HeadlessE2ePrerequisiteState.Found, $"Satt ({t.Name})", $"Frontend {t.FrontendUrl}, API {t.ApiBaseUrl}. Produksjon kan aldri velges.")
            : new("environment", "QA-miljø for testene", HeadlessE2ePrerequisiteState.Missing, "Mangler", "Velg QA-miljøet fra Target Environments.", "Åpne Oppsett", SetupHref));

        // 7. The pipeline itself.
        list.Add(runs.Count > 0
            ? new("pipeline", "Pipeline fra azure-pipelines.yml i repoet", HeadlessE2ePrerequisiteState.Verified, $"Bekreftet ({runs.Count} kjøring(er) importert)", "Resultater fra pipelinen er importert.")
            : new("pipeline", "Pipeline fra azure-pipelines.yml i repoet", HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                "Opprett en pipeline i Azure DevOps fra azure-pipelines.yml etter første pull request, og importer TRX-artefaktet headless-e2e-trx under Resultater.", "Åpne Resultater", ResultsHref));
        return list;
    }

    private static string AccountName(string account) => account is { Length: > 0 } ? account.Split('@')[0] : "Testkontoen";
    private static string RepositoryNameOf(string url) => HeadlessE2eService.RepositoryName(url);
    private static bool IsLocal(string url) => !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    private static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
