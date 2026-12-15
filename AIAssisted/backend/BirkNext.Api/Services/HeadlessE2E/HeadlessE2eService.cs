using System.Reflection;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.AltinnTesting;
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
/// 2026-12-14 Headless E2E (phase 1, proof of concept): settings («Oppsett»), the shipped flows («Testflyter», read), generation and review with
/// «Godkjenn og send» («Generer og gjennomgå»), TRX import from a file («Resultater») and the overview with the prerequisites in plain Norwegian.
/// Reuses Test Data (inputs → testdata/qa.json), the TRX import (TestExecutionImportService), Git Sources' git detection, the unattended login's
/// test identity and the production rule. Calls no environment: the tests run in M2lbE2eTests' own pipeline.
/// </summary>
/// <remarks>
/// Phase 2 (2026-12-14): flows from attended work. The tester picks saved real calls (AQR › Real calls of the QA environment chosen on Oppsett) and
/// gets a proposed flow (<see cref="HeadlessE2eFlowProposer"/>); flows are stored with their source and approval, edited (rename, reorder or remove
/// steps, checks on/off, Test Data per input), approved («Godkjenn testflyt») and only approved flows are generated. A flow is «Utdatert» when a
/// newer saved call of one of its requests has another operation. «Barneprofil» is a seeded flow (<see cref="HeadlessE2eFlowSeeds"/>).
/// Integration flows (2026-12-14, «Skolenærvær rapport»): stages instead of steps, seeded as an «Utkast», approved only with «Denne testflyten
/// oppretter data», generated with the Altinn TT02 target (approved apps from <paramref name="altinnFacts"/>) and the synthetic child and reporter
/// chosen on Oppsett — by alias only; their identifiers live in the variable group.
/// </remarks>
public sealed partial class HeadlessE2eService(HeadlessE2eStore store, HeadlessE2eRepositoryWriter writer, AuthoredTestDataStore testData,
    Func<string?> unattendedTestIdentity, Func<HeadlessE2eGitInstallation> gitInstallation, TimeProvider clock, SavedCallStore? savedCalls = null,
    Func<HeadlessE2eAltinnFacts>? altinnFacts = null, Func<CancellationToken, Task<BirkNext.Integrations.IqrSourceSnapshot?>>? latestSource = null,
    IHeadlessE2eCompiler? compiler = null, BirkNext.Api.Services.GitSources.GitTestAutomationLinks? testAutomation = null)
{
    // 2026-12-15: once per request (the service is scoped), the repository follows the Git Sources link with the role «Test automation».
    private readonly bool _repositoryLinked = SyncRepository(store, testAutomation);

    /// <summary>
    /// The read-time migration and mirror (idempotent). First time: when no Git Sources link has the role «Test automation», the saved repository
    /// address and target branch become one (nothing is cloned or fetched), and the state remembers that the move happened — so a link the person
    /// removes later is not created again. Every time: the link's address and branch are mirrored into the state the generator and git read.
    /// Returns whether a link exists (always true without Git Sources, as in the unit tests).
    /// </summary>
    internal static bool SyncRepository(HeadlessE2eStore store, BirkNext.Api.Services.GitSources.GitTestAutomationLinks? links)
    {
        if (links is null) return true;
        var s = store.Read();
        var link = links.Current();
        if (!s.RepositoryMovedToGitSources)
        {
            if (link is null && s.RepositoryUrl.Trim().Length > 0) link = links.Set(new(s.RepositoryUrl, s.TargetBranch)).Link;
            store.Update(x => x with { RepositoryMovedToGitSources = true });
        }
        if (link is null) return false;
        var url = BirkNext.GitSources.GitTestAutomation.RepositoryOf(link);
        if (url.Length > 0 && (url != s.RepositoryUrl || link.Branch != s.TargetBranch))
            store.Update(x => x with { RepositoryUrl = url, TargetBranch = link.Branch.Length > 0 ? link.Branch : x.TargetBranch });
        return true;
    }

    private HeadlessE2eAltinnFacts Altinn() => altinnFacts?.Invoke() ?? HeadlessE2eAltinnFacts.BuiltIn;

    /// <summary>The reporter saved earlier, else the default one in Test Data › Altinn (there is no separate choice any more).</summary>
    private string Reporter(HeadlessE2eState s) => s.IntegrationReporter is { Length: > 0 } r ? r : Altinn().Reporters.FirstOrDefault()?.Alias ?? "";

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
            IntegrationChild = s.IntegrationChild, IntegrationChildMarked = s.IntegrationChildMarked && s.IntegrationChild.Length > 0, IntegrationReporter = Reporter(s),
            IntegrationChildOptions = Altinn().Children, IntegrationReporterOptions = Altinn().Reporters, ApprovedAltinnApps = Altinn().ApprovedApps,
            IntegrationChildRegistrering = s.IntegrationChildRegistrering, IntegrationDataset = IntegrationDataset, Identities = IdentityViews(s),
            RepositoryLinked = _repositoryLinked,
        };
    }

    public (HeadlessE2eSettingsView? Settings, IReadOnlyList<string> Errors) SaveSettings(HeadlessE2eSettingsUpdate update)
    {
        var errors = new List<string>();
        // 2026-12-15: with Git Sources the repository and target branch are the «Test automation» link's (System Settings › Git Sources); a save
        // from Azure DevOps › Pipelines keeps them as they are and never fails because no repository is linked yet.
        var fromGitSources = testAutomation is not null;
        var current = store.Read();
        var url = fromGitSources ? current.RepositoryUrl : (update.RepositoryUrl ?? "").Trim();
        if (!fromGitSources && !ValidRepository(url)) errors.Add("Repo-adressen må være en Azure DevOps-adresse (https://dev.azure.com/<organisasjon>/<prosjekt>/_git/<repo>) eller en lokal mappe for test.");
        var branch = fromGitSources ? current.TargetBranch : (update.TargetBranch ?? "").Trim();
        if (!fromGitSources && !Regex.IsMatch(branch, "^[A-Za-z0-9][A-Za-z0-9/_.-]*$") || branch.StartsWith(HeadlessE2eNames.BranchPrefix, StringComparison.Ordinal)) errors.Add("Målgrenen har et ugyldig navn.");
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
        var facts = Altinn();
        var child = update.IntegrationChild?.Trim();
        if (child is { Length: > 0 } && facts.Children.All(c => c.Alias != child))
            errors.Add($"Barnet «{child}» finnes ikke blant de syntetiske barna i Test Data › Altinn.");
        else if (child is { Length: > 0 } && E2eIntegrationTestData.InputProblem("barnet", "integration.child",
                     new Dictionary<string, E2eInputValue> { ["integration.child"] = new(child, "Oppsett", true, HeadlessE2eIntegrationNames.ChildVariable) }) is { } childProblem)
            errors.Add(childProblem);
        var reporter = update.IntegrationReporter?.Trim();
        if (reporter is { Length: > 0 } && facts.Reporters.All(r => r.Alias != reporter))
            errors.Add($"Innsenderen «{reporter}» finnes ikke blant de syntetiske innsenderne i Test Data › Altinn.");
        var registrering = update.IntegrationChildRegistrering?.Trim();
        if (registrering is { Length: > 0 } && (!Guid.TryParse(registrering, out var parsedRegistrering) || parsedRegistrering == Guid.Empty))
            errors.Add("barnRegistreringId for integrasjonsbarnet må være en GUID (fra M2LB QA, for det syntetiske barnet).");
        var identities = new List<HeadlessE2eIdentityInput>();
        var primaryAccount = account.Length > 0 ? account : unattendedTestIdentity() ?? "";
        var primary = primaryAccount.Contains('@') ? primaryAccount[..primaryAccount.IndexOf('@')] : primaryAccount;
        foreach (var identity in update.Identities ?? [])
        {
            var identityName = (identity.Name ?? "").Trim();
            var identityAccount = (identity.Account ?? "").Trim();
            if (!E2eIdentities.IsValidName(identityName)) { errors.Add($"Navnet «{identityName}» kan bare ha små bokstaver, tall og bindestrek (3–40 tegn, for eksempel testbruker-begrenset)."); continue; }
            if (string.Equals(identityName, primary, StringComparison.OrdinalIgnoreCase)) { errors.Add($"«{identityName}» er testkontoen. Velg et annet navn."); continue; }
            if (identities.Any(i => i.Name == identityName)) { errors.Add($"Identiteten «{identityName}» står to ganger."); continue; }
            if (identityAccount.Length > 0 && !Regex.IsMatch(identityAccount, E2eMasking.EmailPatternText + "$"))
            { errors.Add($"Kontoen til «{identityName}» må være en adresse. Passordet legges aldri inn her."); continue; }
            identities.Add(new(identityName, identityAccount));
        }
        if (errors.Count > 0) return (null, errors);
        store.Update(s =>
        {
            var newChild = child ?? s.IntegrationChild;
            // A new child must be marked again: the mark is the user's word for exactly this child.
            var marked = newChild.Length > 0 && (update.IntegrationChildMarked ?? (s.IntegrationChildMarked && newChild == s.IntegrationChild));
            return s with
            {
                RepositoryUrl = url, TargetBranch = branch, VariableGroup = group, TestAccount = account, Target = update.Target, RoleConfirmedByUser = update.RoleConfirmedByUser,
                IntegrationChild = newChild, IntegrationChildMarked = marked, IntegrationReporter = reporter ?? s.IntegrationReporter,
                IntegrationChildRegistrering = registrering ?? s.IntegrationChildRegistrering, Identities = update.Identities is null ? s.Identities : identities,
            };
        });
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

    // ── Testflyter ────────────────────────────────────────────────────────────────────────────────────────────────────────────────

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
        var outdated = OutdatedOf(record);
        var state = HeadlessE2eFlowRules.State(record, outdated);
        var problems = Problems(record, flow, data, inputProblems, flow.Integration is null ? null : AltinnTarget());
        var last = runs.Select(run => (run, result: run.Flows.FirstOrDefault(f => f.FlowId == flow.FlowId)))
            .FirstOrDefault(x => x.result is not null && x.result.Message != HeadlessE2eResultMapper.NotInFile);
        var calls = CallsOf(record.ProfileId);
        return new HeadlessE2eFlowView(flow.FlowId, flow.Name, flow.Description, flow.RequiredRole,
            flow.Classification == E2eClassification.ReadOnly ? "Leser bare" : "Endrer data",
            record.ApprovedBy is { } by && state != HeadlessE2eFlowState.Utkast ? by : "Ikke godkjent",
            [.. record.Draft.Inputs.Where(i => flow.Inputs.Any(f => f.Key == i.Key))
                .Select(i => new HeadlessE2eInputView(i.Key, i.Description, i.TestDataReference, data.GetValueOrDefault(i.Key)?.Value, inputProblems.GetValueOrDefault(i.Key)))],
            [.. record.Draft.Steps.Select((d, n) => StepView(flow.Steps[n], d, calls) with
            {
                Case = d.Case is { } c ? new TestflowCoverView(n + 1, c.Display, c.Title, c.PlanId, c.PlanName, c.CaseId) : null,
                Bindings = [.. (d.Case?.Bindings ?? new Dictionary<string, string>()).Select(b => $"{b.Key} ← {{var:{b.Value}}}")],
            })],
            [.. (flow.NotCovered ?? []).Select(n => new HeadlessE2eNotCoveredView(n.Number, n.Name, n.Reason))],
            problems)
        {
            Source = record.Origin.ToString(), SourceText = HeadlessE2eFlowRules.SourceText(record.Origin), State = state,
            StateReason = HeadlessE2eFlowRules.StateReason(record, state, outdated), Seeded = record.SeedId is not null, ApprovedAt = record.ApprovedAt,
            ApproveBlockedReason = record.Protected ? "Testflyten er felles og godkjent slik BirkNext leverer den. Bruk «Lag kopi» for å endre den."
                : problems.Count > 0 ? "Rett det som står under «Kan ikke godkjennes ennå» først."
                : state == HeadlessE2eFlowState.Godkjent ? "Testflyten er allerede godkjent slik den er." : null,
            Variables = HeadlessE2eFlowRules.Variables(flow), Notes = record.Notes,
            LastResult = last.result?.Status, LastResultCause = last.result?.Cause, LastResultAt = last.result is null ? null : last.run.RunStartedAt ?? last.run.ImportedAt,
            IsIntegration = flow.Integration is not null,
            Stages = flow.Integration is { } i ? [.. i.Stages.OrderBy(x => x.Number).Select(x => StageView(x, Reporter(store.Read()), TestAccount(store.Read())))] : [],
            ChangesDataText = flow.Integration is { } ci
                ? $"Endrer data i TT02/QA: sender inn {ci.Altinn.AppId} som den syntetiske innsenderen for det syntetiske barnet, og kjeden behandler rapporten videre i QA. Kjøres bare om natten, én kjøring om gangen per barn og periode."
                : null,
            RunReference = flow.Integration?.RunReference,
            Coverage = flow.Integration is { } cov ? HeadlessE2eResultMapper.CoverageText(cov) : null,
            Covers = Covers(record.Draft), Protected = record.Protected, OutdatedByCase = CaseOutdated(record) is not null,
            CanReset = record.SeedId is not null && record.Draft.ContentHash() != record.SeedHash,
        };
    }

    private static HeadlessE2eStageView StageView(E2eStage s, string reporter, string testAccount) =>
        new(s.Number, s.Name, HeadlessE2eResultMapper.StageKindText(s.Kind), s.System, s.Identity switch
        {
            E2eIdentity.IdPortenTestReporter => reporter.Length > 0 ? $"Syntetisk innsender «{reporter}» (ID-porten TEST)" : "Syntetisk innsender (ID-porten TEST) – ingen i Test Data › Altinn",
            E2eIdentity.TestAccount => testAccount.Length > 0 ? $"Testkontoen {testAccount.Split('@')[0]}" : "Testkontoen",
            _ => "Ingen – kan ikke leses",
        }, s.Observable, s.Expectation)
        {
            ChangesData = s.ChangesData, WaitLimit = s.Wait?.Describe(), WaitAssumed = s.Wait?.Assumed == true, WaitSource = s.Wait?.Source, Follows = s.Follows,
            NotObservableReason = s.NotObservableReason, Implemented = s.Implemented, Covers = s.Covers, ConfirmedBy = s.ConfirmedBy,
        };

    /// <summary>Altinn TT02 with the apps approved for this BirkNext (backend AltinnTesting:ApprovedApps).</summary>
    private E2eAltinnTarget AltinnTarget() => new(E2eAltinnGuard.Tt02, [.. Altinn().ApprovedApps]);

    private static HeadlessE2eStepView StepView(E2eStep s, HeadlessE2eDraftStep d, IReadOnlyList<SavedCall> calls) =>
        new(s.Number, s.Name, s.ApiArea, s.Kind == E2eStepKind.GraphQl ? "GraphQL" : "REST", s.Method, s.Path, s.OperationName, s.Document, s.VariablesJson,
            [.. s.Captures.Select(c => $"{c.Name} fra {c.Path}")], [.. s.Checks.Select(c => c.Describe())], s.Origin)
        {
            Key = d.Key,
            CheckItems = [.. d.Checks.Select((c, i) => new HeadlessE2eCheckView(i, c.Check.Describe(), c.Check.Kind.ToString(), c.Enabled, c.Reason))],
            SourceCall = d.SourceCallId is null ? null
                : calls.FirstOrDefault(c => c.Id == d.SourceCallId) is { } call ? $"{call.Name} (lagret {call.SavedAt.ToLocalTime():dd.MM.yyyy HH:mm})"
                : "Det lagrede kallet er slettet; testflyten har sin egen kopi av kallet",
            Expect = s.Expect?.Describe(), ExpectKind = s.Expect?.Kind.ToString(), ExpectStatus = s.Expect?.Status, Identity = s.Identity,
        };

    /// <summary>What stops approval (and generation): the generator's own validation, an input without Test Data, and a missing role.</summary>
    private static List<string> Problems(HeadlessE2eFlowRecord record, E2eFlow flow, SortedDictionary<string, E2eInputValue> data, Dictionary<string, string> inputProblems, E2eAltinnTarget? altinn = null)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(flow.RequiredRole)) problems.Add("Velg rollen testkontoen trenger i QA.");
        problems.AddRange(inputProblems.Values);
        if (altinn is not null && E2eAltinnGuard.TargetProblem(altinn) is { } target) problems.Add(target);
        problems.AddRange(HeadlessE2eGenerator.ValidateFlow(flow, new E2eTestDataFile { Inputs = data, Altinn = altinn })
            .Where(p => !p.StartsWith("Testdata mangler", StringComparison.Ordinal) || inputProblems.Count == 0));
        return [.. problems.Distinct()];
    }

    /// <summary>The inputs of <paramref name="flows"/> read from Test Data (the tester's current version of each resource).</summary>
    private (SortedDictionary<string, E2eInputValue> Values, Dictionary<string, string> Problems) Inputs(IEnumerable<E2eFlow> flows)
    {
        var values = new SortedDictionary<string, E2eInputValue>(StringComparer.Ordinal);
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        var s = store.Read();
        var facts = Altinn();
        foreach (var input in flows.SelectMany(f => f.Inputs).DistinctBy(i => i.Key))
        {
            // Integration flows: the synthetic child and reporter chosen on Oppsett, by alias; the identifiers are read from the variable group.
            if (input.TestDataReference == HeadlessE2eIntegrationNames.ChildReference)
            {
                var child = s.IntegrationChild;
                if (child.Length == 0) problems[input.Key] = "Velg det syntetiske barnet for integrasjonsflyter i Test Data › Messages & XML (et eget barn som bare nattlige kjøringer bruker).";
                else if (facts.Children.All(c => c.Alias != child)) problems[input.Key] = $"Barnet «{child}» finnes ikke lenger blant de syntetiske barna i Test Data › Altinn. Velg et annet under Oppsett.";
                else if (!s.IntegrationChildMarked) problems[input.Key] = $"Barnet «{child}» er ikke merket for integrasjonsflyter. Merk det i Test Data › Messages & XML.";
                else values[input.Key] = new E2eInputValue(child, $"Test Data › integrasjonsbarn «{child}» (Altinn)", true, HeadlessE2eIntegrationNames.ChildVariable);
                continue;
            }
            if (input.TestDataReference == HeadlessE2eSeedFlows.ChildRegistrationReference)
            {
                if (s.IntegrationChildRegistrering is not { Length: > 0 } registrering)
                    problems[input.Key] = "Skriv barnRegistreringId for integrasjonsbarnet i Test Data › Messages & XML (rapportlesingen i M2LB trenger den).";
                else values[input.Key] = new E2eInputValue(registrering, "Test Data › integrasjonsbarnets barnRegistreringId i M2LB QA");
                continue;
            }
            if (input.TestDataReference == HeadlessE2eIntegrationNames.ReporterReference)
            {
                var reporter = Reporter(s);
                if (reporter.Length == 0) problems[input.Key] = "Legg til en syntetisk innsender (ID-porten TEST) i Test Data › Altinn.";
                else if (facts.Reporters.All(r => r.Alias != reporter)) problems[input.Key] = $"Innsenderen «{reporter}» finnes ikke lenger i Test Data › Altinn. Velg en annen i Test Data › Altint.";
                else values[input.Key] = new E2eInputValue(reporter, $"Test Data › innsender «{reporter}» (Altinn)", true, E2eIdPortenTestSettings.ReporterVariable);
                continue;
            }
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

    // ── Testflyter: lagrede kall → forslag, endre, godkjenne, slette ──────────────────────────────────────────────────────────────

    /// <summary>The saved real calls of the QA environment chosen on Oppsett (the app's own files left out), newest first.</summary>
    public HeadlessE2eSavedCallsView SavedCalls()
    {
        var target = store.Read().Target;
        if (target is null) return new(null, "Velg et QA-miljø som aktivt i Target Environments, og åpne Headless E2E › Oversikt. Testflyter lages fra de lagrede kallene til det miljøet.", []);
        var calls = CallsOf(target.Id).Where(HeadlessE2eSavedCalls.Offered).Select(HeadlessE2eSavedCalls.View).ToList();
        return new(target.Name, calls.Count == 0 ? $"Ingen lagrede kall for {target.Name}. Lagre kall i API Quality Review › Real calls først (med verdier på)." : null, calls);
    }

    public HeadlessE2eProposeResult Propose(HeadlessE2eProposeRequest request)
    {
        var target = store.Read().Target;
        var name = (request.Name ?? "").Trim();
        if (target is null) return new(false, "Velg et QA-miljø som aktivt i Target Environments først.", null, [], []);
        if (name.Length is 0 or > 80) return new(false, "Gi testflyten et navn (høyst 80 tegn).", null, [], []);
        var ids = (request.CallIds ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) return new(false, "Velg minst ett lagret kall.", null, [], []);
        if (ids.Count > MaxCallsPerFlow) return new(false, $"En testflyt kan ha høyst {MaxCallsPerFlow} steg.", null, [], []);
        var all = CallsOf(target.Id);
        var chosen = ids.Select(id => all.FirstOrDefault(c => c.Id == id)).ToList();
        if (chosen.Any(c => c is null)) return new(false, "Et av kallene finnes ikke lenger. Last siden på nytt.", null, [], []);

        var records = Records();
        var flowId = HeadlessE2eFlowRules.FlowId(name, records.Select(r => r.Draft.FlowId));
        if (records.Any(r => HeadlessE2eGenerator.ClassName(r.Draft.Name) == HeadlessE2eGenerator.ClassName(name)))
            return new(false, $"En testflyt med navnet «{name}» (eller et som gir samme testnavn) finnes allerede. Velg et annet navn.", null, [], []);
        var proposal = HeadlessE2eFlowProposer.Propose(flowId, name, [.. chosen.Select(c => HeadlessE2eSavedCalls.Map(c!))], [.. HeadlessE2eSavedCalls.Candidates(testData).Where(c => !c.Reference.StartsWith(NegativeValuesPrefix, StringComparison.Ordinal))]);
        var refused = proposal.Refused.Select(r => new HeadlessE2eRefusedCallView(r.CallId, r.Name, r.Reason)).ToList();
        if (proposal.Flow is null) return new(false, "Ingen av kallene kan være med i en testflyt som bare leser. Se årsakene under.", null, refused, proposal.Notes);

        var now = clock.GetUtcNow();
        var record = new HeadlessE2eFlowRecord
        {
            Draft = proposal.Flow, Origin = HeadlessE2eFlowOrigin.SavedCalls, ProfileId = target.Id, CreatedAt = now, UpdatedAt = now, Notes = [.. proposal.Notes],
        };
        store.Update(s => s with { Flows = [.. s.Flows, record] });
        var message = $"Foreslått testflyt «{name}» med {proposal.Flow.Steps.Count} steg" + (refused.Count > 0 ? $"; {refused.Count} kall er ikke tatt med." : ".") + " Se over og godkjenn den.";
        return new(true, message, FlowView(flowId), refused, proposal.Notes);
    }

    public HeadlessE2eFlowActionResult Edit(string flowId, HeadlessE2eFlowEdit edit)
    {
        var record = Records().FirstOrDefault(r => r.Draft.FlowId == flowId);
        if (record is null) return new(false, "Testflyten finnes ikke.", null, []);
        if (record.Protected) return new(false, "Testflyten er felles og kan ikke endres.", FlowView(flowId), ["Testflyten er felles (Fra BirkNext · felles). Bruk «Lag kopi» for å endre den."]);
        var errors = new List<string>();
        var name = (edit.Name ?? "").Trim();
        if (name.Length is 0 or > 80) errors.Add("Gi testflyten et navn (høyst 80 tegn).");
        else if (Records().Any(r => r.Draft.FlowId != flowId && HeadlessE2eGenerator.ClassName(r.Draft.Name) == HeadlessE2eGenerator.ClassName(name)))
            errors.Add($"En annen testflyt har et navn som gir samme testnavn som «{name}».");
        var steps = new List<HeadlessE2eDraftStep>();
        foreach (var e in edit.Steps ?? [])
        {
            var step = record.Draft.Steps.FirstOrDefault(s => s.Key == e.Key);
            if (step is null || steps.Any(s => s.Key == e.Key)) { errors.Add("Stegene stemmer ikke med testflyten. Last siden på nytt."); break; }
            if ((e.Checks ?? []).Count != step.Checks.Count) { errors.Add($"Sjekkene i steget «{step.Step.Name}» stemmer ikke med testflyten. Last siden på nytt."); break; }
            var stepName = (e.Name ?? "").Trim();
            var expect = step.Step.Expect;
            if (e.Expect is not null)
            {
                if (e.Expect.Length == 0) expect = null;
                else if (!Enum.TryParse<E2eExpectKind>(e.Expect, out var kind)) { errors.Add($"Ukjent forventning «{e.Expect}» i steget «{step.Step.Name}»."); break; }
                else if (e.ExpectStatus is { } code && code is not (403 or 404)) { errors.Add($"Forventet status i steget «{step.Step.Name}» må være 403 eller 404."); break; }
                else expect = new E2eExpect(kind, kind == E2eExpectKind.Denied ? e.ExpectStatus : null);
            }
            var identity = step.Step.Identity;
            if (e.Identity is not null)
            {
                var chosen = e.Identity.Trim();
                var primaryName = TestAccount(store.Read()) is { } ta && ta.Contains('@') ? ta[..ta.IndexOf('@')] : TestAccount(store.Read());
                if (chosen.Length == 0 || string.Equals(chosen, primaryName, StringComparison.OrdinalIgnoreCase)) identity = null;
                else if (store.Read().Identities.All(i => i.Name != chosen)) { errors.Add($"Identiteten «{chosen}» finnes ikke. Legg den til under System Settings › Azure DevOps › Pipelines."); break; }
                else identity = chosen;
            }
            var checks = step.Checks.Select((c, i) => c with { Enabled = e.Checks![i] }).ToList();
            foreach (var add in e.AddChecks ?? [])
            {
                if (!Enum.TryParse<E2eCheckKind>(add.Kind, out var kind) || kind is E2eCheckKind.Status or E2eCheckKind.NoGraphQlErrors && checks.Any(c => c.Check.Kind == kind))
                { errors.Add($"Sjekken «{add.Kind}» kan ikke legges til i steget «{step.Step.Name}»."); continue; }
                var path = (add.Path ?? "").Trim();
                if (kind is not (E2eCheckKind.Status or E2eCheckKind.NoGraphQlErrors) && !Regex.IsMatch(path, @"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*|\[\d+\])*$"))
                { errors.Add($"Skriv en JSON-sti for sjekken (for eksempel data.barn.birkId) i steget «{step.Step.Name}»."); continue; }
                var expected = (add.Expected ?? "").Trim();
                if (kind is E2eCheckKind.EqualsValue or E2eCheckKind.CountEquals && expected.Length == 0)
                { errors.Add($"Sjekken «{path}» trenger en forventet verdi (for eksempel {{input:child.birkId}})."); continue; }
                if (kind is E2eCheckKind.EqualsValue && !expected.StartsWith('{'))
                { errors.Add($"Forventet verdi for «{path}» må komme fra Test Data eller et tidligere steg ({{input:…}} eller {{var:…}}), aldri en verdi skrevet inn."); continue; }
                if (kind is E2eCheckKind.CountEquals && !int.TryParse(expected, out _)) { errors.Add($"Antallet for «{path}» må være et tall."); continue; }
                var label = add.Label is { Length: > 0 } l ? l.Trim() : null;
                checks.Add(new HeadlessE2eDraftCheck(new E2eCheck(kind, path.Length > 0 ? path : null, expected.Length > 0 ? expected : null, label), true, "Lagt til av testeren"));
            }
            steps.Add(step with
            {
                Step = step.Step with { Name = stepName.Length > 0 ? stepName : step.Step.Name, Expect = expect, Identity = identity },
                Checks = checks,
            });
        }
        if (steps.Count == 0 && errors.Count == 0 && record.Draft.Integration is null) errors.Add("En testflyt må ha minst ett steg. Slett testflyten i stedet.");
        var inputs = record.Draft.Inputs.ToList();
        foreach (var binding in edit.Inputs ?? [])
        {
            var i = inputs.FindIndex(x => x.Key == binding.Key);
            if (i < 0) { errors.Add($"Inngangen «{binding.Key}» finnes ikke i testflyten."); continue; }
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
        return new(true, view.State == HeadlessE2eFlowState.Godkjent ? "Lagret. Testflyten er fortsatt godkjent." : "Lagret. Godkjenn testflyten for å generere den.", view, []);
    }

    public HeadlessE2eFlowActionResult Approve(string flowId, HeadlessE2eApproveRequest request)
    {
        var record = Records().FirstOrDefault(r => r.Draft.FlowId == flowId);
        if (record is null) return new(false, "Testflyten finnes ikke.", null, []);
        // 2026-12-14 (missing things 3.1): a protected flow is approved as BirkNext ships it; its approval is not changed here either.
        if (record.Protected) return new(false, "Testflyten er felles og godkjent slik BirkNext leverer den.", FlowView(flowId), ["Testflyten er felles (Fra BirkNext · felles). Bruk «Lag kopi» for å endre den."]);
        var by = (request.ApprovedBy ?? "").Trim();
        if (by.Length is 0 or > 80) return new(false, "Skriv hvem som godkjenner.", FlowView(flowId), ["Skriv hvem som godkjenner."]);
        var view = FlowView(flowId)!;
        if (view.Problems.Count > 0) return new(false, "Testflyten kan ikke godkjennes ennå.", view, view.Problems);
        if (view.IsIntegration && !request.ConfirmCreatesData)
            return new(false, "Bekreft at testflyten oppretter data.", view, ["Kryss av for «Denne testflyten oppretter data» for å godkjenne en integrasjonsflyt."]);
        // Never approved silently over a changed operation: «Oppdater fra nyeste kall» shows the difference and makes the flow an Utkast first.
        if (view.State == HeadlessE2eFlowState.Utdatert)
            return view.OutdatedByCase
                ? new(false, "Oppdater fra testtilfellet først.", view, ["Testflyten er utdatert. Bruk «Oppdater fra testtilfellet», se forskjellen og godkjenn deretter."])
                : new(false, "Oppdater fra nyeste kall først.", view, ["Testflyten er utdatert. Bruk «Oppdater fra nyeste kall», se forskjellen og godkjenn deretter."]);
        var draft = record.Draft;
        var now = clock.GetUtcNow();
        store.Update(s => s with
        {
            Flows = [.. s.Flows.Select(f => f.Draft.FlowId == flowId ? f with { Draft = draft, ApprovedBy = by, ApprovedAt = now, ApprovedHash = draft.ContentHash(), UpdatedAt = now } : f)],
        });
        AddHistory([new(flowId, now, "Godkjent", $"Godkjent av {by}")]);
        return new(true, $"«{view.Name}» er godkjent og genereres neste gang du bruker «Generer og gjennomgå».", FlowView(flowId), []);
    }

    /// <summary>Deletes a flow. A shipped flow stays deleted until «Gjenopprett manglende» (the seeding rule).</summary>
    public bool Delete(string flowId)
    {
        if (Records().All(r => r.Draft.FlowId != flowId)) return false;
        // 2026-12-14 (Testflyt): a protected («felles») flow is read-only; it leaves only through BirkNext.
        if (Records().First(r => r.Draft.FlowId == flowId).Protected) return false;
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
        var approved = records.Where(r => HeadlessE2eFlowRules.State(r, OutdatedOf(r)) == HeadlessE2eFlowState.Godkjent)
            .Select(r => r.Draft.ToFlow()).ToList();
        var (values, inputProblems) = Inputs(approved);
        problems.AddRange(inputProblems.Values);
        var account = TestAccount(s);
        if (account.Length == 0) problems.Add("Testkontoen mangler. Skriv den under System Settings › Azure DevOps › Pipelines, eller sett opp uinnlogget pålogging i Target Environments.");
        if (s.Target is null) problems.Add("Velg et QA-miljø som aktivt i Target Environments.");
        if (!_repositoryLinked) problems.Add("Ingen repo er koblet for testautomatisering. Koble M2lbE2eTests i System Settings › Git Sources (rollen «Test automation»).");
        if (problems.Count > 0) return null;
        var data = new E2eTestDataFile
        {
            Environments = new(StringComparer.Ordinal) { [EnvironmentKey(s.Target!)] = new(s.Target!.Name, s.Target.Type, s.Target.FrontendUrl.Trim(), s.Target.ApiBaseUrl.Trim(), account,
                Identities(s, approved)) },
            Inputs = values,
            Altinn = approved.Any(f => f.Integration is not null) ? AltinnTarget() : null,
        };
        // 2026-12-14 (Testflyt): the cases the approved flows' steps refer to, with the content hash each step was made from (written to the lock).
        var cases = records.Where(r => approved.Any(f => f.FlowId == r.Draft.FlowId) && r.Draft.Steps.Any(st => st.Case is not null))
            .ToDictionary(r => r.Draft.FlowId, r => (IReadOnlyList<HeadlessE2eCaseReference>)[.. r.Draft.Steps.Select((st, i) => (st, n: i + 1)).Where(x => x.st.Case is not null)
                .Select(x => new HeadlessE2eCaseReference { Step = x.n, CaseId = x.st.Case!.Display, Plan = x.st.Case.PlanName, ContentHash = x.st.Case.ContentHash })], StringComparer.Ordinal);
        var input = new HeadlessE2eGeneratorInput(approved, data, new HeadlessE2eGeneratorSettings(RepositoryName(s.RepositoryUrl), s.TargetBranch, BirkNextVersion, s.VariableGroup),
            cases.Count == 0 ? null : cases);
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
            Message = nothing ? "Ingen endringer: repoet har allerede det BirkNext ville skrive." : $"{diffs.Count} fil(er) endres; {changed} testflyt(er) er lagt til eller endret.",
            Drift = [.. prepared.Drift.Select(d => new HeadlessE2eDriftView(d.Path, d.Text, d.InLibrary))],
            Flows = [.. prepared.Flows.Select(f => new HeadlessE2eFlowChangeView(f.FlowId, f.Name, f.Text) { IsIntegration = input.Flows.Any(x => x.FlowId == f.FlowId && x.Integration is not null) })],
            Files = diffs, Branch = prepared.Branch, UpdatesOpenBranch = prepared.UpdatesOpenBranch,
            PullRequestTitle = HeadlessE2eChanges.PullRequestTitle(changed, BirkNextVersion),
            PullRequestDescription = HeadlessE2eChanges.PullRequestDescription(prepared.Flows, prepared.Generated.Lock, prepared.Drift, prepared.Files, "(den som godkjenner)"),
            PreparedAt = clock.GetUtcNow(), NotGenerated = NotGenerated(),
        };
    }

    /// <summary>The flows that are not generated, and why: only approved flows that are not outdated are written to the repository.</summary>
    public IReadOnlyList<string> NotGenerated() =>
        [.. Records().Select(r => (r, outdated: OutdatedOf(r)))
            .Select(x => (x.r, state: HeadlessE2eFlowRules.State(x.r, x.outdated)))
            .Where(x => x.state != HeadlessE2eFlowState.Godkjent)
            .Select(x => $"{x.r.Draft.Name}: {(x.state == HeadlessE2eFlowState.Utdatert ? "Utdatert" : "Utkast")} – godkjenn testflyten under Testflyter for å generere den.")];

    /// <summary>«Godkjenn og send»: only after «Sjekk før sending» passed for this preview (<see cref="SendCheckedAsync"/>).</summary>
    public Task<HeadlessE2eSendResult> SendAsync(HeadlessE2eSendRequest request, CancellationToken ct) => SendCheckedAsync(request, ct);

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
        // 2026-12-14 (Testflyt): each case a step refers to gets the step's result «fra testflyt» (never replacing a manual result).
        var toCases = await RecordCaseResultsAsync(run, ct);
        AddHistory(run.Flows.Where(f => f.Message != HeadlessE2eResultMapper.NotInFile).Select(f => new HeadlessE2eHistoryEvent(f.FlowId, run.ImportedAt, "Resultat",
            $"Resultat importert ({run.FileName}): {StatusText(f.Status)}")));
        return new(true, $"Importert: {run.Flows.Count(f => f.Status != HeadlessE2eStatus.IkkeKjort || f.Message != HeadlessE2eResultMapper.NotInFile)} testflyt(er) fra {run.FileName}."
            + (toCases > 0 ? $" {toCases} testtilfelle{(toCases == 1 ? "" : "r")} fikk resultatet «fra testflyt»." : ""), run);
    }

    public IReadOnlyList<HeadlessE2eRunView> Runs()
    {
        var s = store.Read();
        var links = Links(s.RepositoryUrl);
        return [.. s.Runs.Select(r => r with { Flows = [.. r.Flows.Select(f => WithFix(f, links))] })];
    }

    // ── Oversikt ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public HeadlessE2eOverview Overview()
    {
        var s = store.Read();
        var latest = s.Runs.FirstOrDefault();
        var links = Links(s.RepositoryUrl);
        var prerequisites = HeadlessE2ePrerequisites.Build(s, gitInstallation(), TestAccount(s), Records().Any(r => r.Draft.Integration is not null) ? Integration(s) : null, _repositoryLinked)
            .Concat(MorePrerequisites(s)).ToList();
        return new HeadlessE2eOverview
        {
            Prerequisites = prerequisites,
            Flows = latest?.Flows.Select(f => WithFix(f, links)).ToList() ?? [.. Flows.Select(f => new HeadlessE2eFlowResultView(f.FlowId, f.Name, HeadlessE2eStatus.IkkeKjort, null, "Ingen resultater importert ennå.", [])
            {
                IsIntegration = f.Integration is not null, Coverage = f.Integration is { } i ? HeadlessE2eResultMapper.CoverageText(i) : null,
            })],
            LatestRun = latest is null ? null : latest with { Flows = [.. latest.Flows.Select(f => WithFix(f, links))] },
            LastSend = s.LastSend, PreviewWaiting = writer.Prepared is not null, GenerationProblems = GenerationProblems(), BirkNextVersion = BirkNextVersion,
            NextStep = NextStep(s, prerequisites, links), SourceGroups = SourceGroups(s), Links = links, PipelineCreated = s.PipelineCreatedAt is not null || s.Runs.Count > 0,
        };
    }

    private HeadlessE2eIntegrationSetup Integration(HeadlessE2eState s) =>
        new(s.IntegrationChild, s.IntegrationChildMarked, Reporter(s), Altinn().ApprovedApps, [.. Records().Where(r => r.Draft.Integration is not null).Select(r => r.Draft.Integration!.Altinn.AppId).Distinct()]);
}

/// <summary>
/// What BirkNext knows about Altinn testing (backend AltinnTesting options): the approved apps and the synthetic children and reporters, by alias
/// and label only — never an identifier.
/// </summary>
public sealed record HeadlessE2eAltinnFacts(IReadOnlyList<string> ApprovedApps, IReadOnlyList<HeadlessE2eIdentityOption> Children, IReadOnlyList<HeadlessE2eIdentityOption> Reporters)
{
    public static HeadlessE2eAltinnFacts Of(AltinnTestingOptions options) => new(
        [.. options.ApprovedApps.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.Ordinal)],
        [.. options.SyntheticChildren.Where(c => AltinnTestingPolicy.IsValidAlias(c.Alias)).Select(c => new HeadlessE2eIdentityOption(c.Alias, c.Label is { Length: > 0 } l ? l : c.Alias))],
        [.. options.UnattendedIdPortenTest.Reporters.Where(r => AltinnTestingPolicy.IsValidAlias(r.Alias)).Select(r => new HeadlessE2eIdentityOption(r.Alias, r.Label is { Length: > 0 } l ? l : r.Alias))]);

    /// <summary>Without backend options: the built-in Skolenærvær identities and no approved app (so nothing is generated for Altinn).</summary>
    public static HeadlessE2eAltinnFacts BuiltIn { get; } = new([],
        [new(SkoleNaervaerTestIdentityDefaults.ChildAlias, SkoleNaervaerTestIdentityDefaults.ChildLabel)],
        [new(SkoleNaervaerTestIdentityDefaults.ReporterAlias, SkoleNaervaerTestIdentityDefaults.ReporterLabel)]);
}

/// <summary>The integration choices the prerequisites are built from.</summary>
public sealed record HeadlessE2eIntegrationSetup(string Child, bool ChildMarked, string Reporter, IReadOnlyList<string> ApprovedApps, IReadOnlyList<string> FlowApps);

/// <summary>git on this machine, from Git Sources' detection: its version and whether Git Credential Manager is the credential helper.</summary>
public sealed record HeadlessE2eGitInstallation(bool Found, string? Version, bool CredentialManager)
{
    public static HeadlessE2eGitInstallation Of(BirkNext.Api.Services.GitSources.GitInstallation git) =>
        new(git.Found, git.Version, git.CredentialHelpers.Any(h => h.Contains("manager", StringComparison.OrdinalIgnoreCase)));
}

/// <summary>
/// The prerequisites on «Oversikt» (design section 12), in plain Norwegian. Never greener than the facts: a user's word is
/// «Bekreftet av bruker (manuelt)», only a successful push or an imported run verifies something, and a blocked run turns its prerequisite red.
/// </summary>
public static class HeadlessE2ePrerequisites
{
    /// <summary>2026-12-15 (Oppsett removed; user-approved: reuse the existing System Settings sections): each prerequisite links straight to
    /// where it is fixed — System Settings › Git Sources (the test automation repository and its target branch; Git and Git Credential Manager),
    /// System Settings › Azure DevOps › Pipelines (variable group, identities, ID-porten TEST names), Target Environments (the active QA
    /// environment) or Test Data (the test child, the integration child).</summary>
    public const string GitSourcesHref = "/admin/system-settings?section=git-sources#gss-test-automation";
    public const string PipelinesHref = "/admin/system-settings?section=azure-devops&tab=pipelines";
    public const string PipelinesIdentitiesHref = PipelinesHref + "#ado-pipelines-identities";
    public const string TargetEnvironmentsHref = "/admin/system-settings?section=target-environments";
    public const string TestDataChildHref = "/test-data?asset=qa-testbarn#td-headless-role";
    public const string TestDataIntegrationHref = "/test-data?section=messages#td-headless-integration";
    public const string GitSourcesText = "Åpne System Settings › Git Sources";
    public const string PipelinesText = "Åpne System Settings › Azure DevOps › Pipelines";
    public const string TargetEnvironmentsText = "Åpne Target Environments";
    public const string TestDataText = "Åpne Test Data";
    public const string ResultsHref = "/headless-e2e/results";

    public static IReadOnlyList<HeadlessE2ePrerequisite> Build(HeadlessE2eState s, HeadlessE2eGitInstallation git, string testAccount, HeadlessE2eIntegrationSetup? integration = null,
        bool repositoryLinked = true)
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
                ? new("git", "Git på denne maskinen", HeadlessE2ePrerequisiteState.Missing, "Git Credential Manager mangler",
                    $"Git {git.Version} er funnet, men ingen Git Credential Manager. Uten den kan ikke git logge inn mot Azure DevOps.", "Installer Git for Windows på nytt med Git Credential Manager.")
                : new("git", "Git på denne maskinen", HeadlessE2ePrerequisiteState.Found, "Funnet", $"Git {git.Version}. Påloggingen er din vanlige (Git Credential Manager); BirkNext leser eller lagrer aldri passord eller token."));

        // 2. The repository and write access for branches.
        var confirmed = s.FirstPushAt is { } first && s.FirstPushRepository == s.RepositoryUrl;
        list.Add(!repositoryLinked
            ? new("repository", "Repo for testautomatisering", HeadlessE2ePrerequisiteState.Missing, "Mangler",
                "Ingen repo i System Settings › Git Sources har rollen «Test automation». Koble M2lbE2eTests og målgrenen der; BirkNext sender bare egne grener dit, med din git og Git Credential Manager.",
                "Koble test-automatiseringsrepoet", BirkNext.GitSources.GitTestAutomation.LinkHref)
            : confirmed
            ? new("repository", "Skrivetilgang til repoet", HeadlessE2ePrerequisiteState.Verified, $"Bekreftet (første push {Date(s.FirstPushAt!.Value)})",
                "BirkNext har sendt en gren hit. main er beskyttet av repoet; BirkNext sender aldri dit.")
            : new("repository", "Skrivetilgang til repoet", HeadlessE2ePrerequisiteState.NotConfirmed, "Opprettet – tilgang ikke bekreftet",
                "Repoet er opprettet i Azure DevOps. Tilgangen bekreftes første gang BirkNext sender en gren («Godkjenn og send»). Logg inn med git én gang på denne maskinen først.",
                GitSourcesText, GitSourcesHref));

        // 3. The test account's role for the test child.
        var roleBlocked = latest?.Flows.Any(f => f.Status == HeadlessE2eStatus.Blokkert && f.Cause == "Rolle") == true;
        list.Add(roleBlocked
            ? new("role", "Testkontoens rolle i QA", HeadlessE2ePrerequisiteState.Missing, "Mangler (Blokkert: rolle i siste kjøring)",
                latest!.Flows.First(f => f.Cause == "Rolle").Message, "Be om rollen i QA, og kjør pipelinen igjen.")
            : greenRun is not null
                ? new("role", "Testkontoens rolle i QA", HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({Date(greenRun.RunStartedAt ?? greenRun.ImportedAt)})", "En bestått testflyt har lest barnet som testkontoen.")
                : s.RoleConfirmedByUser
                    ? new("role", "Testkontoens rolle i QA", HeadlessE2ePrerequisiteState.UserConfirmed, "Bekreftet av bruker (manuelt)",
                        "Du har sagt at testkontoen ser testbarnet i QA. BirkNext har ikke sjekket det; den første grønne kjøringen i pipelinen bekrefter det.")
                    : new("role", "Testkontoens rolle i QA", HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                        "Testkontoen trenger en rolle i QA som kan lese testbarnet (rolle og enhet). Bekreft det på testbarnet i Test Data når rollen er gitt.", TestDataText, TestDataChildHref));

        // 4. The variable group with the secret, and the pipeline's access to it.
        var secretMissing = latestBlocked is { Cause: "Innlogging" } b && b.Message.Contains(HeadlessE2eNames.PasswordVariable, StringComparison.Ordinal);
        // 2026-12-15 («too much text»): a short title; the group and the variable are copyable codes, the rest is in the detail.
        const string secretTitle = "Variabelgruppe med passord";
        IReadOnlyList<string> secretCodes = [s.VariableGroup, HeadlessE2eNames.PasswordVariable];
        list.Add(secretMissing
            ? new("secret", secretTitle, HeadlessE2ePrerequisiteState.Missing, "Mangler (siste kjøring fant ikke passordet)", latestBlocked!.Message, "Legg inn E2E_TEST_PASSWORD som hemmelig verdi i gruppen, og gi pipelinen tilgang.", null, secretCodes)
            : signInRun is not null
                ? new("secret", secretTitle, HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({Date(signInRun.RunStartedAt ?? signInRun.ImportedAt)})", "Påloggingen kjørte i pipelinen, så passordet ble lest.", Codes: secretCodes)
                : new("secret", secretTitle, HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                    $"Gruppen {s.VariableGroup} (Pipelines › Library) med hemmelig {HeadlessE2eNames.PasswordVariable}, og pipelinen har tilgang til gruppen. BirkNext kan ikke se Azure DevOps; det bekreftes når en importert TRX viser at påloggingen kjørte.",
                    "Åpne Resultater", ResultsHref, secretCodes));

        // 5. The hidden sign-in where the pipeline runs (Entra, Conditional Access).
        var signInBlocked = latestBlocked is { Cause: "Innlogging" } && !secretMissing;
        list.Add(signInBlocked
            ? new("sign-in", "Skjult pålogging i pipelinen", HeadlessE2ePrerequisiteState.Missing, "Stoppet i siste kjøring", latestBlocked!.Message,
                "Les årsaken over. MFA og betinget tilgang avgjøres utenfor BirkNext.")
            : signInRun is not null
                ? new("sign-in", "Skjult pålogging i pipelinen", HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({Date(signInRun.RunStartedAt ?? signInRun.ImportedAt)})", "Testkontoen logget inn uten at noen var til stede.")
                : new("sign-in", "Skjult pålogging i pipelinen", HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                    "Entra kan stoppe en skjult pålogging der pipelinen kjører (betinget tilgang). Det vises første gang en TRX importeres."));

        // 6. The QA environment: the active Target Environment (saved here when the tester uses it; Oversikt compares it with the active one).
        list.Add(s.Target is { } t
            ? new("environment", "QA-miljø for testene", HeadlessE2ePrerequisiteState.Found, $"Satt ({t.Name})", $"Frontend {t.FrontendUrl}, API {t.ApiBaseUrl}. Produksjon kan aldri velges.")
            : new("environment", "QA-miljø for testene", HeadlessE2ePrerequisiteState.Missing, "Mangler", "Velg et QA-miljø som aktivt i Target Environments.", TargetEnvironmentsText, TargetEnvironmentsHref));

        // 7. The pipeline itself.
        list.Add(runs.Count > 0
            ? new("pipeline", "Pipeline i Azure DevOps", HeadlessE2ePrerequisiteState.Verified, $"Bekreftet ({runs.Count} kjøring(er) importert)", "Resultater fra pipelinen er importert.")
            : new("pipeline", "Pipeline i Azure DevOps", HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                "Opprett en pipeline i Azure DevOps fra azure-pipelines.yml etter første pull request, og importer TRX-artefaktet headless-e2e-trx under Resultater.", "Åpne Resultater", ResultsHref));
        if (integration is not null) list.AddRange(Integration(s, integration));
        return list;
    }

    /// <summary>
    /// Integration flows: one row per identity and the approved app. Nothing here is green before an imported nightly run proves it — choosing a
    /// child or a reporter on Oppsett is a choice, and marking the child is the user's word.
    /// </summary>
    private static IEnumerable<HeadlessE2ePrerequisite> Integration(HeadlessE2eState s, HeadlessE2eIntegrationSetup setup)
    {
        var results = s.Runs.SelectMany(r => r.Flows.Where(f => f.IsIntegration).Select(f => (run: r, flow: f))).ToList();
        var latest = s.Runs.FirstOrDefault(r => r.Flows.Any(f => f.IsIntegration && f.Message != HeadlessE2eResultMapper.NotInFile))?.Flows.FirstOrDefault(f => f.IsIntegration);
        var started = results.FirstOrDefault(x => x.flow.Steps.FirstOrDefault() is { Status: HeadlessE2eStatus.Bestatt or HeadlessE2eStatus.Feilet });
        var startedAt = started.run is null ? "" : Date(started.run.RunStartedAt ?? started.run.ImportedAt);
        bool LatestBlocked(string cause, string? mentions = null) => latest is { Status: HeadlessE2eStatus.Blokkert } l && l.Cause == cause
            && (mentions is null || l.Message.Contains(mentions, StringComparison.Ordinal));
        var group = s.VariableGroup;

        // The ID-porten TEST client (from IQR's Altinn test configuration): its values live only in the variable group.
        const string clientTitle = "ID-porten TEST-klient";
        IReadOnlyList<string> clientCodes = [group, "IDPORTEN_TEST_CLIENT_ID", "IDPORTEN_TEST_CLIENT_SECRET", "IDPORTEN_TEST_REDIRECT_URI", "IDPORTEN_TEST_SCOPES"];
        yield return LatestBlocked("Innlogging", "IDPORTEN_TEST_")
            ? new("integration-client", clientTitle, HeadlessE2ePrerequisiteState.Missing, "Mangler (siste nattlige kjøring)", latest!.Message,
                "Legg verdiene fra Integration Quality Review › Altinn-testkonfigurasjon inn i variabelgruppen; hemmeligheten som hemmelig verdi.", null, clientCodes)
            : started.run is not null
                ? new("integration-client", clientTitle, HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({startedAt})", "Innsenderen logget inn i ID-porten TEST og fikk Altinn-token i pipelinen.", Codes: clientCodes)
                : new("integration-client", clientTitle, HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet",
                    "Bruk den samme ID-porten TEST-klienten som Integration Quality Review › Altinn-testkonfigurasjon. BirkNext ser ikke variabelgruppen; det bekreftes av første nattlige kjøring.",
                    "Åpne Resultater", ResultsHref, clientCodes);

        // The synthetic reporter.
        const string reporterTitle = "Syntetisk innsender";
        IReadOnlyList<string> reporterCodes = ["IDPORTEN_TEST_REPORTER_PID", group];
        yield return setup.Reporter.Length == 0
            ? new("integration-reporter", reporterTitle, HeadlessE2ePrerequisiteState.Missing, "Mangler", "Test Data › Altinn har ingen syntetisk innsender (TestID, PRIV i Altinn TT02).", TestDataText, TestDataIntegrationHref)
            : LatestBlocked("Rolle") || LatestBlocked("Innlogging", "IDPORTEN_TEST_REPORTER_PID")
                ? new("integration-reporter", reporterTitle, HeadlessE2ePrerequisiteState.Missing, "Stoppet i siste nattlige kjøring", latest!.Message,
                    "Sjekk at innsenderen er en TestID-person med PRIV i TT02, og at identifikatoren ligger i variabelgruppen.", null, reporterCodes)
                : started.run is not null
                    ? new("integration-reporter", reporterTitle, HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({startedAt})", $"Innsenderen «{setup.Reporter}» opprettet en instans i Altinn TT02.", Codes: reporterCodes)
                    : new("integration-reporter", reporterTitle, HeadlessE2ePrerequisiteState.NotConfirmed, "Valgt – ikke bekreftet",
                        $"Innsenderen «{setup.Reporter}» (TestID, PRIV i Altinn TT02). Legg identifikatoren som hemmelig IDPORTEN_TEST_REPORTER_PID i {group}. Det bekreftes av første nattlige kjøring.",
                        Codes: reporterCodes);

        // The synthetic child, reserved for integration flows.
        const string childTitle = "Syntetisk barn for integrasjon";
        IReadOnlyList<string> childCodes = [HeadlessE2eIntegrationNames.ChildVariable, group];
        yield return setup.Child.Length == 0 || !setup.ChildMarked
            ? new("integration-child", childTitle, HeadlessE2ePrerequisiteState.Missing, setup.Child.Length == 0 ? "Mangler" : "Ikke merket",
                "Integrasjonsflyter bruker bare et eget syntetisk Test-Norge-barn som ingen annen test bruker. Et vanlig QA-barn som B022-0059 avvises.", TestDataText, TestDataIntegrationHref, childCodes)
            : LatestBlocked("Testdata")
                ? new("integration-child", childTitle, HeadlessE2ePrerequisiteState.Missing, "Avvist i siste nattlige kjøring", latest!.Message, "Rett barnet eller variabelen og kjør igjen.", null, childCodes)
                : started.run is not null && started.flow.Steps[0].Status == HeadlessE2eStatus.Bestatt
                    ? new("integration-child", childTitle, HeadlessE2ePrerequisiteState.Verified, $"Bekreftet av kjøring ({startedAt})", "Altinn godtok rapporten for barnet uten valideringsfeil.", Codes: childCodes)
                    : new("integration-child", childTitle, HeadlessE2ePrerequisiteState.UserConfirmed, "Merket av bruker (manuelt)",
                        $"Du har merket barnet «{setup.Child}» for integrasjonsflyter. Legg identifikatoren som hemmelig {HeadlessE2eIntegrationNames.ChildVariable} i variabelgruppen; første nattlige kjøring bekrefter den.",
                        Codes: childCodes);

        // The Altinn app is approved for this BirkNext.
        var missingApps = setup.FlowApps.Where(a => !setup.ApprovedApps.Contains(a, StringComparer.Ordinal)).ToList();
        const string appTitle = "Godkjent Altinn-app i TT02";
        IReadOnlyList<string> appCodes = [.. setup.FlowApps];
        yield return missingApps.Count > 0
            ? new("integration-app", appTitle, HeadlessE2ePrerequisiteState.Missing, "Ikke godkjent",
                $"{string.Join(", ", missingApps)} er ikke godkjent for denne BirkNext (backend AltinnTesting:ApprovedApps). Integrasjonsflyten genereres ikke.", null, null, appCodes)
            : new("integration-app", appTitle, HeadlessE2ePrerequisiteState.Found, "Godkjent i BirkNext", "Bare TT02; produksjon er alltid stengt.", Codes: appCodes);
    }

    private static string AccountName(string account) => account is { Length: > 0 } ? account.Split('@')[0] : "Testkontoen";
    private static string RepositoryNameOf(string url) => HeadlessE2eService.RepositoryName(url);
    private static bool IsLocal(string url) => !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    private static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
