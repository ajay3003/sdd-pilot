using BirkNext.Readiness;
using BirkNext.TestData;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using P = BirkNext.Web.Services.TestDataPresentation;

namespace BirkNext.Web.Pages;

/// <summary>Test Data page logic (markup: TestDataPage.razor). Tabs, the grouped library, built-in sets and Restore, requests and lifecycle actions.</summary>
public partial class TestDataPage
{
    // Consumer requirement context from a deep link (/test-data?consumer=…&variable=…&dataType=…). Generic: any consumer id and type.
    [SupplyParameterFromQuery(Name = "consumer")] public string? Consumer { get; set; }
    /// <summary>"Review Test Data" from a consumer (e.g. a Connected System binding): the asset alias to find (prefills the search, nothing else).</summary>
    [SupplyParameterFromQuery(Name = "asset")] public string? FocusAsset { get; set; }
    /// <summary>A built-in set to show (e.g. <c>set=kode67</c> from the Kode 6/7 page): the Data tab with that group open and focused.</summary>
    [SupplyParameterFromQuery(Name = "set")] public string? FocusSet { get; set; }
    /// <summary>"Create Test Data" from a Connected System requirement: the semantic role and contexts to prefill (never saved by following the link).</summary>
    [SupplyParameterFromQuery(Name = "role")] public string? CreateRole { get; set; }
    [SupplyParameterFromQuery(Name = "appliesTo")] public string? CreateAppliesTo { get; set; }
    [SupplyParameterFromQuery(Name = "consumerType")] public string? ConsumerType { get; set; }
    [SupplyParameterFromQuery(Name = "consumerName")] public string? ConsumerName { get; set; }
    [SupplyParameterFromQuery(Name = "operation")] public string? Operation { get; set; }
    [SupplyParameterFromQuery(Name = "variable")] public string? Variable { get; set; }
    [SupplyParameterFromQuery(Name = "in")] public string? In { get; set; }
    [SupplyParameterFromQuery(Name = "dataType")] public string? DataType { get; set; }
    [SupplyParameterFromQuery(Name = "contentType")] public string? ContentType { get; set; }
    [SupplyParameterFromQuery(Name = "schema")] public string? Schema { get; set; }
    [SupplyParameterFromQuery(Name = "environment")] public string? RequestEnvironment { get; set; }
    [SupplyParameterFromQuery(Name = "section")] public string? SectionQuery { get; set; }
    /// <summary>"xml" opens the XML fixture builder directly (the Messages & XML tab's next step).</summary>
    [SupplyParameterFromQuery(Name = "create")] public string? Create { get; set; }

    // ── Tabs ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    // The message tab: generic wording (no system or project names in generic UI code); the readiness inside names the connected system.
    private const string MessageTab = "messages", MessageTabLabel = "Messages & XML", MessageReadinessHeading = "Ready for message tests?";
    private static readonly (string Key, string Label)[] Tabs = [("data", "Data"), (MessageTab, MessageTabLabel), ("requests", "Requests"), ("maintenance", "Maintenance")];

    /// <summary>Old and new <c>?section=</c> values → the tab: assets → Data; overview and fixtures → Messages & XML; requests → Requests; null when unknown.</summary>
    public static string? MapSection(string? section) => section?.Trim().ToLowerInvariant() switch
    {
        "data" or "assets" => "data",
        "messages" or "altinn" or "overview" or "fixtures" => MessageTab,
        "requests" => "requests",
        "maintenance" => "maintenance",
        _ => null,
    };

    /// <summary>The tab in the URL; without one, a deep link chooses (a consumer request → Requests, Create XML or a role to create → Messages & XML).</summary>
    private string Section => MapSection(SectionQuery)
        ?? (Consumer is { Length: > 0 } ? "requests"
            : FocusAsset is { Length: > 0 } || FocusSet is { Length: > 0 } ? "data"
            : Create == "xml" || CreateRole is { Length: > 0 } ? MessageTab : "data");

    /// <summary>Requests is shown only when a consumer needs something (an open or linked requirement, or a deep link), or when asked for.</summary>
    private bool ShowRequests => Section == "requests" || Consumer is { Length: > 0 } || _consumers is { Requirements.Count: > 0 };

    private IReadOnlyList<(string Key, string Label)> VisibleTabs => [.. Tabs.Where(t => t.Key != "requests" || ShowRequests)];

    private string TabCount(string key) => key switch
    {
        "data" when _catalog is { } c => $" ({c.Assets.Count})",
        "requests" when _consumers?.Overview is { OpenRequirements: > 0 } o => $" ({o.OpenRequirements} open)",
        _ => "",
    };

    private string? _focusAfterRender;

    private void SelectTab(string key)
    {
        if (Services.GetService(typeof(NavigationManager)) is not NavigationManager nav) return;
        nav.NavigateTo(nav.GetUriWithQueryParameters(new Dictionary<string, object?> { ["section"] = key, ["create"] = null }));
    }

    /// <summary>Arrow keys, Home and End move between tabs (automatic activation); focus follows the selected tab.</summary>
    private Task OnTabKeyAsync(KeyboardEventArgs e)
    {
        var keys = VisibleTabs.Select(t => t.Key).ToList();
        var index = keys.IndexOf(Section);
        var next = e.Key switch
        {
            "ArrowRight" => keys[(index + 1) % keys.Count],
            "ArrowLeft" => keys[(index - 1 + keys.Count) % keys.Count],
            "Home" => keys[0],
            "End" => keys[^1],
            _ => null,
        };
        if (next is null || next == Section) return Task.CompletedTask;
        _focusAfterRender = $"td-tab-{next}";
        SelectTab(next);
        return Task.CompletedTask;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_focusAfterRender is not { } id || _loading) return;
        _focusAfterRender = null;
        try { await JS.InvokeVoidAsync("birknextFocusElement", id); }
        catch (JSException) { } catch (InvalidOperationException) { }
    }

    // ── Messages & XML: one next step from the shared readiness ─────────────────────────────────────────────────────────────────────────

    private TestDataTesterStatus? _readiness;
    private Task OnReadiness(TestDataTesterStatus? status) { _readiness = status; return Task.CompletedTask; }

    /// <summary>The Messages & XML tab's next step: one primary step, never several equal buttons. Altinn-only, so it is not on the Data tab.</summary>
    /// <summary>2026-12-15 (ReadinessPage migration): the page's prerequisites as engine facts — the catalog read (Blocker), items not approved,
    /// missing built-ins and review flags (Limits; tests use the data with less), and on Messages &amp; XML the session identities and the XML
    /// fixture from the shared tester readiness (Limits with the fix that was «Next step»). One pill + one card; never greener than the rows.</summary>
    private BirkNext.Ui.ReadinessReport Readiness
    {
        get
        {
            const string area = "Test Data";
            var facts = new List<ReadinessFact>();
            if (_error is not null || _catalog is not { } catalog)
            {
                facts.Add(ReadinessFact.Blocker(area, "Catalog read", "could not be loaded") with { Tip = _error });
                return BirkNext.Ui.ReadinessReport.Evaluate(facts);
            }
            facts.Add(ReadinessFact.Ok(area, "Catalog read", $"{catalog.Assets.Count} items"));
            var waiting = catalog.Assets.Count(a => P.Status(a) is TestDataAssetStatus.Draft or TestDataAssetStatus.NeedsReview);
            facts.Add(waiting > 0
                ? ReadinessFact.Limit(area, "Items approved", $"{waiting} waiting for approval") with { Tip = "Approve an item in its row. Tests only use approved Test Data." }
                : ReadinessFact.Ok(area, "Items approved"));
            if (_builtIns is { Removed: true })
                facts.Add(ReadinessFact.Limit(area, "Built-in data present", "some missing") with { Tip = "Restore the built-in defaults with the button above, or add your own." });
            if (_reviewFlags.Count > 0)
                facts.Add(ReadinessFact.Limit(area, "Checked after source change", $"{_reviewFlags.Count} to review") with { Tip = "Source Change Impact found a changed schema or data-model entity behind these items." });
            if (Section == MessageTab && _readiness is { } r)
            {
                foreach (var role in r.Roles)
                    facts.Add(role.Ready ? ReadinessFact.Ok("Message tests", $"Approved {role.Role.ToLowerInvariant()}")
                        : ReadinessFact.Limit("Message tests", $"Approved {role.Role.ToLowerInvariant()}", role.Status, new($"Choose an approved {role.Role.ToLowerInvariant()}", "test-data?section=messages#td-session-heading"))
                            with { Tip = "An XML fixture needs approved test identities first." });
                facts.Add(r.Xml == TestDataXmlReadinessState.Ready
                    ? ReadinessFact.Ok("Message tests", "XML fixture", r.Fixture?.Label ?? r.Fixture?.Alias)
                    : ReadinessFact.Limit("Message tests", "XML fixture", r.XmlText, new(r.Fixture is null ? "Generate missing XML fixture" : "Review the XML fixture", "test-data?section=messages&create=xml")));
            }
            return BirkNext.Ui.ReadinessReport.Evaluate(facts);
        }
    }

    // ── State and loading ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private TestDataDataType? RequestedType => Enum.TryParse<TestDataDataType>(DataType, out var t) ? t : null;
    /// <summary>Generic: the consumer's own name, or its id as words ("performance-test-review" → "Performance test review"); Test Data keeps no consumer list.</summary>
    private string ConsumerLabel => ConsumerName is { Length: > 0 } name ? name : Consumer is { Length: > 0 } c ? char.ToUpperInvariant(c[0]) + c[1..].Replace('-', ' ') : "a consumer";

    private ITestDataApiService? _api;
    private TestDataCatalogView? _catalog;
    private TestDataConsumerView? _consumers;
    private TestDataAssetDetail? _detail;
    private List<TestDataMatch>? _matches;
    private IReadOnlyList<(string Id, string Label)> _scopes = [];
    private string? _error, _reloadError, _detailError, _openId, _matchesFor, _confirmed, _actionStatus, _requestStatus;
    private bool _loading = true, _busy, _filtersOpen;
    private string _query = "", _reqStatus = "", _reqConsumer = "";
    private string _quick = "all";
    private const string NoRole = "(none)";

    // ── 2026-12-10 (user: «Add pagination and filters to testdata page just like testplan»): chip filters, sort, «Show more» per group. ──
    public enum ListOrder { Name, Status, Type }
    private ListOrder _order = ListOrder.Name;
    /// <summary>Chosen options per filter: options in one filter widen (OR), filters narrow each other (AND).</summary>
    private Dictionary<string, HashSet<string>> _chosen = [];
    private readonly Dictionary<string, int> _limits = [];
    private const int PageStep = 10;
    private const string FilterStorageKey = "birknext.test-data.filters";

    private static readonly IReadOnlyList<(string Key, string Label)> FilterKeys =
    [
        ("status", "Status"), ("type", "Data type"), ("role", "Role"), ("applies", "Applies to"), ("scope", "Scope"), ("source", "Source"),
        ("contract", "Contract"), ("usage", "Usage"), ("consumer", "Consumer"),
    ];
    /// <summary>Always shown; the rest sit under «More filters» unless one of their options is chosen.</summary>
    private static readonly HashSet<string> MainFilters = ["status", "type"];

    private int Limit(string group) => _limits.GetValueOrDefault(group, PageStep);
    /// <summary>The group's first page(s), and the item just saved even when it is further down.</summary>
    private IEnumerable<TestDataAssetSummary> Visible(AssetGroup group) => group.Assets.Where((a, i) => i < Limit(group.Key) || a.Alias == _highlight);
    private bool IsChosen(string key, string value) => _chosen.GetValueOrDefault(key)?.Contains(value) == true;

    private Task ToggleFilter(string key, string value)
    {
        var set = _chosen.GetValueOrDefault(key) ?? [];
        if (!set.Remove(value)) set.Add(value);
        if (set.Count == 0) _chosen.Remove(key); else _chosen[key] = set;
        return FiltersChangedAsync();
    }

    private Task SetQuick(string value) { _quick = value; return FiltersChangedAsync(); }
    private Task SetQuery(string value) { _query = value; return FiltersChangedAsync(); }
    private Task SetOrder(string? value) { _order = Enum.TryParse<ListOrder>(value, out var o) ? o : ListOrder.Name; return FiltersChangedAsync(); }

    private async Task ClearFiltersAsync() { ClearFilters(); await FiltersChangedAsync(); }

    private sealed record StoredFilters(string? Quick, Dictionary<string, List<string>>? Chosen, string? Order, string? Search);

    /// <summary>A filter change shows the first page of every group again, and is remembered in this browser.</summary>
    private async Task FiltersChangedAsync()
    {
        _limits.Clear();
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new StoredFilters(_quick, _chosen.ToDictionary(c => c.Key, c => c.Value.ToList()), _order.ToString(), _query));
            await JS.InvokeVoidAsync("localStorage.setItem", FilterStorageKey, json);
        }
        catch (Exception e) when (e is not OperationCanceledException) { }   // not remembered; the filter still applies
    }

    private async Task LoadFiltersAsync()
    {
        try
        {
            if (await JS.InvokeAsync<string?>("localStorage.getItem", FilterStorageKey) is not { Length: > 0 } json) return;
            var stored = System.Text.Json.JsonSerializer.Deserialize<StoredFilters>(json);
            if (stored is null) return;
            _quick = stored.Quick is "all" or "approval" or "approved" or "unused" ? stored.Quick : "all";
            _chosen = (stored.Chosen ?? []).Where(c => FilterKeys.Any(k => k.Key == c.Key) && c.Value.Count > 0).ToDictionary(c => c.Key, c => c.Value.ToHashSet(StringComparer.Ordinal));
            _order = Enum.TryParse<ListOrder>(stored.Order, out var o) ? o : ListOrder.Name;
            _query = stored.Search ?? "";
            if (_chosen.Keys.Any(k => !MainFilters.Contains(k))) _filtersOpen = true;
        }
        catch (Exception e) when (e is not OperationCanceledException) { }   // nothing remembered (or unreadable): the defaults apply
    }

    /// <summary>The values an asset has for one filter (several for «Applies to» and «Consumer»).</summary>
    private IEnumerable<string> ValuesOf(string key, TestDataAssetSummary asset, IReadOnlyList<TestDataUsageReference> usages, IReadOnlyList<TestDataAssetUsage> workspaceUsages) => key switch
    {
        "status" => [P.Status(asset).ToString()],
        "type" => [P.DataType(asset).ToString()],
        "role" => [asset.SemanticRole is { Length: > 0 } role ? role : NoRole],
        "applies" => asset.AppliesTo ?? [],
        "scope" => [P.Scope(asset)],
        "source" => [asset.Source],
        "contract" => [P.ContractLabel(asset)],
        "usage" => [UsedTotal(asset, workspaceUsages) > 0 ? "used" : "unused"],
        "consumer" => usages.Where(u => u.AssetId == asset.Id).Select(u => P.Consumer(u.Consumer)).Distinct(),
        _ => [],
    };

    private string OptionLabel(string key, string value) => key switch
    {
        "status" => Enum.TryParse<TestDataAssetStatus>(value, out var s) ? TestDataCatalogRules.Label(s) : value,
        "type" => Enum.TryParse<TestDataDataType>(value, out var t) ? TestDataDataTypes.Label(t) : value,
        "role" => TestDataSemanticRoles.Label(value == NoRole ? "" : value),
        "applies" => TestDataContexts.Label(value),
        "usage" => value == "used" ? "Used" : "Not used",
        _ => value,
    };

    /// <summary>The options that occur, each with how many items it would show given the other filters (a chosen option stays, also at 0).</summary>
    private List<(string Value, string Label, int Count)> Options(string key, TestDataCatalogView catalog, IReadOnlyList<TestDataUsageReference> usages, IReadOnlyList<TestDataAssetUsage> workspaceUsages)
    {
        var others = Matching(catalog, usages, workspaceUsages, except: key).ToList();
        return [.. catalog.Assets.SelectMany(a => ValuesOf(key, a, usages, workspaceUsages)).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal)
            .Select(v => (Value: v, Label: OptionLabel(key, v), Count: others.Count(a => ValuesOf(key, a, usages, workspaceUsages).Contains(v))))
            .Where(o => o.Count > 0 || IsChosen(key, o.Value))
            .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Search, «Show» and every chosen filter except <paramref name="except"/>.</summary>
    private IEnumerable<TestDataAssetSummary> Matching(TestDataCatalogView catalog, IReadOnlyList<TestDataUsageReference> usages, IReadOnlyList<TestDataAssetUsage> workspaceUsages, string? except = null) =>
        catalog.Assets
            .Where(asset => P.Matches(asset, _query, usages))
            .Where(asset => _quick switch
            {
                "approval" => NeedsApproval(asset),
                "approved" => P.Status(asset) == TestDataAssetStatus.Approved,
                "unused" => UsedTotal(asset, workspaceUsages) == 0,
                _ => true,
            })
            .Where(asset => _chosen.Where(c => c.Key != except).All(c => ValuesOf(c.Key, asset, usages, workspaceUsages).Any(c.Value.Contains)));
    private (string Alias, string Text)? _rowStatus;
    private readonly HashSet<string> _collapsed = ["deprecated"];

    private int SelectFilterCount => _chosen.Values.Sum(v => v.Count);
    private bool FiltersActive => _query.Length > 0 || _quick != "all" || SelectFilterCount > 0;
    private void ClearFilters() { _query = ""; _chosen = []; _quick = "all"; _limits.Clear(); }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            _api = TestDataApiService.Resolve(Services);
            await LoadFiltersAsync();
            if (FocusAsset is { Length: > 0 and <= 64 } focus) { ClearFilters(); _query = focus; }
            await ReloadAsync(null);
            if (FocusSet is { Length: > 0 } set) { _collapsed.Remove($"set-{set}"); _focusAfterRender = $"td-group-set-{set}-toggle"; }
            // 2026-12-15: links from Headless E2E › Oversikt land on its card: #td-headless-role opens the linked item (qa-testbarn) with its
            // confirmation, #td-headless-integration is the card on Messages & XML.
            if (Services.GetService(typeof(NavigationManager)) is NavigationManager nav && new Uri(nav.Uri).Fragment.TrimStart('#') is { Length: > 0 } fragment)
            {
                if (fragment == "td-headless-role" && _catalog?.Assets.FirstOrDefault(x => x.Alias == FocusAsset) is { } linked)
                {
                    await ToggleAsync(linked);
                    _focusAfterRender = fragment;
                }
                else if (fragment == "td-headless-integration" && Section == MessageTab) _focusAfterRender = fragment;
            }
            if (Services.GetService(typeof(IFrontendAnalysisContextFactory)) is IFrontendAnalysisContextFactory contexts
                && (await contexts.GetActiveContextAsync()).ActiveProfileOrNull is { } profile)
                _scopes = [(profile.Id, $"{profile.Name} ({profile.EnvironmentType})")];
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { _error = "The Test Data catalog could not be reached: the backend address is not configured."; }
        finally { _loading = false; }
    }

    private async Task RetryAsync()
    {
        _error = null;
        _api ??= TestDataApiService.Resolve(Services);
        await ReloadAsync(null);
    }

    /// <summary>Reloads everything. A failed reload after an action keeps the list on screen and says so inline (only the first load shows the error page).</summary>
    private async Task ReloadAsync(string? _)
    {
        if (_api is null) return;
        var (catalog, error) = await _api.CatalogAsync();
        if (catalog is null && _catalog is not null && error is not null) _reloadError = error;
        else { _catalog = catalog; _error = error; _reloadError = null; }
        (_consumers, _) = await _api.ConsumersAsync();
        // Hosts and test doubles that do not provide the flags give none (never an error on this page).
        _reviewFlags = _api.ReviewFlagsAsync() is { } flags ? await flags ?? [] : [];
        // Re-read on every reload, so deleting (or restoring) a built-in item shows (or hides) the notice without a page reload.
        _builtIns = _api.BuiltInDefaultsAsync() is { } builtIns ? await builtIns : null;
        await LoadTestPlanUsagesAsync();
    }

    // ── «Used by»: testplan cases that name an alias (read-only, for the selected project) ─────────────────────────────────────────────

    private TestDataTestPlanUsages? _planUsages;
    private string? _planUsagesError, _projectKey;
    private bool _projectChecked;

    /// <summary>The selected project (Target Environment → Project, as the workspace knows it); null when none is selected.</summary>
    private async Task<string?> SelectedProjectAsync()
    {
        if (Services.GetService(typeof(ICurrentWorkspaceProjection)) is not ICurrentWorkspaceProjection projection) return null;
        try { return projection.GetAsync() is { } read && (await read)?.ProjectSlug is { Length: > 0 } slug ? slug : null; }
        catch (InvalidOperationException) { return null; }
    }

    private async Task LoadTestPlanUsagesAsync()
    {
        if (_api is null) return;
        if (!_projectChecked) { _projectKey = await SelectedProjectAsync(); _projectChecked = true; }
        if (_projectKey is not { } project) { _planUsages = null; _planUsagesError = null; return; }
        if (_api.TestPlanUsagesAsync(project) is not { } call) return;
        var (usages, error) = await call;
        _planUsages = usages;
        _planUsagesError = usages is null ? error ?? "The testplans could not be read." : null;
    }

    /// <summary>The testplan cases that name the asset's alias (one read per page load, counted per alias); null when no project is selected or
    /// the testplans could not be read, so «Used by» then counts consumers only.</summary>
    private int? PlanCaseCount(TestDataAssetSummary asset) =>
        _planUsages is null ? null : _planUsages.Usages.Where(u => u.Alias == asset.Alias).Select(u => (u.PlanId, u.CaseId)).Distinct().Count();

    /// <summary>Consumers plus testplan cases (consumers only without a project): what «Used by», «Not used» and the Usage filter count.</summary>
    private int UsedTotal(TestDataAssetSummary asset, IReadOnlyList<TestDataAssetUsage> workspaceUsages) =>
        TestDataAssetWorkspace.Consumers(asset, workspaceUsages) + (PlanCaseCount(asset) ?? 0);

    private IReadOnlyList<TestDataTestPlanUsage> PlanUsagesOf(TestDataAssetSummary asset) =>
        [.. (_planUsages?.Usages ?? []).Where(u => u.Alias == asset.Alias)];

    /// <summary>The case in the workspace that lists the plan (Technical Testing for a technical plan, else Manual Testing).</summary>
    private static string CaseHref(TestDataTestPlanUsage usage) =>
        $"{TestingWorkspaceRoutes.Plan(BirkNext.TestPlanning.TestPlanKinds.InTechnicalTesting(usage.PlanKind))}?draft={usage.PlanId}&case={Uri.EscapeDataString(usage.CaseId)}";

    // Assets a stored Source Change Impact run marked for review (MT-6). Shown as a reason to re-validate; nothing is changed or cleared here.
    private IReadOnlyList<TestDataReviewFlag> _reviewFlags = [];

    // ── Built-in sets ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private TestDataBuiltInDefaults? _builtIns;
    private string? _builtInsMessage;
    private (string Key, string Text)? _setMessage;

    /// <summary>The built-in set an asset belongs to, from the backend's set list (alias and provider), never from an alias prefix.</summary>
    private TestDataBuiltInSet? SetOf(TestDataAssetSummary asset) => _builtIns?.Sets.FirstOrDefault(s => s.Contains(asset.SourceId, asset.Alias));

    /// <summary>2026-12-09: the seed badge's tooltip — when the set is seeded, and what a delete or a reset does.</summary>
    private static string SeedTitle(TestDataBuiltInSet? set) =>
        $"{set?.Trigger ?? "Seeded by BirkNext"}. Synthetic, and editable like your own data. Deleted stays deleted until Restore; a reset seeds it again like a fresh installation.";
    private TestDataBuiltInItem? ItemOf(TestDataAssetSummary asset) => SetOf(asset)?.Items.FirstOrDefault(i => i.Alias == asset.Alias);

    private static string MissingSummary(TestDataBuiltInDefaults state) =>
        state.Sets.Where(s => s.Missing > 0).Select(s => $"{s.Missing} {(s.Missing == 1 ? "item" : "items")} in {s.Label}").ToList() is { Count: > 0 } parts ? ": " + string.Join("; ", parts) : "";

    /// <summary>Restore (explicit): the missing items of one set (<paramref name="set"/>), or of every set. An existing, edited item is never overwritten.</summary>
    /// <summary>2026-12-09: «Reset to default» for one set, after a confirmation (it overwrites edits; added data keeps them as earlier versions).</summary>
    private async Task ResetBuiltInsAsync(TestDataBuiltInSet set)
    {
        if (_api is null) return;
        var edited = set.Items.Count(i => i.Edited);
        var confirm = Services.GetService(typeof(BirkNext.Ui.IConfirmService)) as BirkNext.Ui.IConfirmService;
        if (confirm is null || !await confirm.AskAsync(new BirkNext.Ui.ConfirmOptions($"Reset «{set.Label}» to default?",
                (edited > 0 ? $"{edited} item(s) you edited get BirkNext's original values. " : "") + "Missing items are added back. Rows you added to a seeded data set are kept, and your earlier versions stay in each item's history. Your own Test Data is not touched.",
                "Reset to default", "Cancel", Danger: edited > 0))) return;
        _busy = true;
        try
        {
            var (reset, error) = await _api.ResetBuiltInDefaultsAsync(set.Key);
            if (reset is not null) await ReloadAsync(null);
            _setMessage = (set.Key, reset is null ? error ?? "The set could not be reset." : $"Reset to default: {reset.Count} item(s).");
        }
        finally { _busy = false; }
    }

    private async Task RestoreBuiltInsAsync(string? set)
    {
        if (_api is null) return;
        _busy = true;
        try
        {
            var setLabel = set is null ? null : _builtIns?.Sets.FirstOrDefault(s => s.Key == set)?.Label ?? set;
            var itemLabels = (_builtIns?.Sets ?? []).SelectMany(s => s.Items).GroupBy(i => i.Alias, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Label, StringComparer.Ordinal);
            var (restored, error) = await _api.RestoreBuiltInDefaultsAsync(set);
            string text;
            if (restored is null) text = error ?? "The built-in defaults could not be restored.";
            else
            {
                await ReloadAsync(null);
                // Labels from the reloaded catalog (then the set's own label), not raw aliases; the alias is the fallback for an item without a label.
                var labels = (_catalog?.Assets ?? []).GroupBy(a => a.Alias, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Label, StringComparer.Ordinal);
                string Name(string alias) => labels.GetValueOrDefault(alias) is { Length: > 0 } label ? label : itemLabels.GetValueOrDefault(alias) is { Length: > 0 } item ? item : alias;
                text = restored.Count > 0 ? $"Restored: {string.Join(", ", restored.Select(Name))}."
                    : set is null ? "The built-in defaults already exist." : $"Nothing was missing in {setLabel}.";
            }
            if (set is null) { _builtInsMessage = text; _setMessage = null; }
            else { _setMessage = (set, text); _builtInsMessage = null; }
        }
        finally { _busy = false; }
    }

    // ── Library: quick filters, groups ────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record AssetGroup(string Key, string Label, TestDataBuiltInSet? Set, List<TestDataAssetSummary> Assets);

    private static bool NeedsApproval(TestDataAssetSummary asset) => P.Status(asset) is TestDataAssetStatus.Draft or TestDataAssetStatus.NeedsReview;

    private IReadOnlyList<(string Value, string Label, int? Count)> QuickFilters(TestDataCatalogView catalog, IReadOnlyList<TestDataAssetUsage> workspaceUsages) =>
    [
        ("all", "All", null),
        ("approval", "Needs approval", catalog.Assets.Count(NeedsApproval)),
        ("approved", "Approved", catalog.Assets.Count(a => P.Status(a) == TestDataAssetStatus.Approved)),
        ("unused", "Not used", catalog.Assets.Count(a => UsedTotal(a, workspaceUsages) == 0)),
    ];

    /// <summary>Built-in sets first (each its own group, labelled), then the tester's own data, then deprecated items (collapsed, history).</summary>
    private List<AssetGroup> Groups(List<TestDataAssetSummary> shown)
    {
        var groups = new List<AssetGroup>();
        var deprecated = shown.Where(a => P.Status(a) == TestDataAssetStatus.Deprecated).ToList();
        var rest = shown.Where(a => P.Status(a) != TestDataAssetStatus.Deprecated).ToList();
        foreach (var set in _builtIns?.Sets ?? [])
        {
            var inSet = rest.Where(a => set.Contains(a.SourceId, a.Alias)).ToList();
            rest.RemoveAll(inSet.Contains);
            // A set whose items are all missing still shows (with Restore missing), unless the tester is filtering.
            if (inSet.Count > 0 || set.Missing > 0 && !FiltersActive) groups.Add(new($"set-{set.Key}", $"Built-in · {set.Label}", set, inSet));
        }
        if (rest.Count > 0) groups.Add(new("yours", "Your data", null, rest));
        if (deprecated.Count > 0) groups.Add(new("deprecated", "Deprecated", null, deprecated));
        return groups;
    }

    private static string GroupSummary(AssetGroup group, int drafts) =>
        $"{group.Assets.Count} {(group.Assets.Count == 1 ? "item" : "items")}"
        + (drafts > 0 ? $" · {drafts} {(drafts == 1 ? "needs" : "need")} approval" : "")
        + (group.Set is { Missing: > 0 } set ? $" · {set.Missing} missing" : "")
        + (group.Set?.Items.Count(i => i.Edited) is > 0 and var edited ? $" · {edited} edited" : "");

    private void ToggleGroup(string key) { if (!_collapsed.Remove(key)) _collapsed.Add(key); }

    private static string StatusMeaning(TestDataAssetStatus status) => status switch
    {
        TestDataAssetStatus.Approved => "tests use this version.",
        TestDataAssetStatus.Draft => "approve it to let tests use this version.",
        TestDataAssetStatus.NeedsReview => "it changed or needs a check; approve it to let tests use this version.",
        TestDataAssetStatus.Deprecated => "kept for history; not offered for new use.",
        _ => "",
    };

    private List<TestDataAssetSummary> Filtered(TestDataCatalogView catalog, IReadOnlyList<TestDataUsageReference> usages, IReadOnlyList<TestDataAssetUsage> workspaceUsages)
    {
        var matching = Matching(catalog, usages, workspaceUsages);
        return [.. _order switch
        {
            ListOrder.Status => matching.OrderBy(a => TestDataCatalogRules.Label(P.Status(a)), StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Alias, StringComparer.Ordinal),
            ListOrder.Type => matching.OrderBy(a => TestDataDataTypes.Label(P.DataType(a)), StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Alias, StringComparer.Ordinal),
            _ => matching.OrderBy(a => a.Alias, StringComparer.Ordinal),
        }];
    }

    // ── Row and detail actions ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private async Task ToggleAsync(TestDataAssetSummary asset)
    {
        if (_openId == asset.Id) { _openId = null; return; }
        _openId = asset.Id; _detail = null; _detailError = null;
        if (_api is null) return;
        var (detail, error) = await _api.AssetAsync(asset.Id);
        _detail = detail; _detailError = error;
    }

    /// <summary>Approves the current version. The outcome is shown in the row (next to the button); when a filter may hide the row, at the top.</summary>
    private async Task ApproveAsync(TestDataAssetSummary asset)
    {
        if (_api is null) return;
        _busy = true;
        try
        {
            var error = await _api.ApproveAsync(asset.Id);
            if (error is not null) { _actionStatus = error; return; }
            var text = $"{asset.Alias} approved (this version, scope {P.Scope(asset)}).";
            if (_quick != "all" || _chosen.ContainsKey("status")) { _actionStatus = text; _rowStatus = null; }
            else { _rowStatus = (asset.Alias, text); _actionStatus = null; }
            await ReloadAsync(null);
        }
        finally { _busy = false; }
    }

    private async Task ApproveAllAsync(string groupLabel, IReadOnlyList<TestDataAssetSummary> drafts)
    {
        if (_api is null) return;
        _busy = true;
        try
        {
            var problems = new List<string>();
            foreach (var asset in drafts)
                if (await _api.ApproveAsync(asset.Id) is { } error) problems.Add($"{asset.Alias}: {error}");
            _rowStatus = null;
            _actionStatus = $"{drafts.Count - problems.Count} of {drafts.Count} drafts in {groupLabel} approved (their current versions)."
                + (problems.Count > 0 ? " Not approved: " + string.Join("; ", problems) : "");
            await ReloadAsync(null);
        }
        finally { _busy = false; }
    }

    private async Task DeprecateAsync(TestDataAssetSummary asset)
    {
        if (_api is null) return;
        _busy = true;
        try
        {
            var error = await _api.DeprecateAsync(asset.Id);
            _actionStatus = error ?? $"{asset.Alias} deprecated: kept for history and existing references, no longer offered for new usage. It is listed under Deprecated.";
            if (error is null) await ReloadAsync(null);
        }
        finally { _busy = false; }
    }

    private async Task UnbindAsync(TestDataUsageReference usage)
    {
        if (_api is null) return;
        _busy = true;
        try
        {
            var error = await _api.UnbindAsync(usage.Id);
            _actionStatus = error ?? $"{P.Consumer(usage.Consumer)} no longer uses {usage.AssetId}. The data is unchanged; the requirement stays open.";
            if (error is null) await ReloadAsync(null);
        }
        finally { _busy = false; }
    }

    private async Task RemoveRequirementAsync(ConsumerTestDataRequirement requirement)
    {
        if (_api is null) return;
        _busy = true;
        try
        {
            var error = await _api.RemoveRequirementAsync(requirement.Id);
            _actionStatus = error ?? $"Requirement of {P.Consumer(requirement.Consumer)} removed. Data chosen for it stays in use until you stop using it.";
            if (error is null) await ReloadAsync(null);
        }
        finally { _busy = false; }
    }

    private async Task FindMatchesAsync(ConsumerTestDataRequirement requirement)
    {
        if (_matchesFor == requirement.Id) { _matchesFor = null; _matches = null; return; }
        _matchesFor = requirement.Id; _confirmed = null;
        // The shared deterministic matcher over the catalog on screen: side-effect free, nothing is bound.
        _matches = TestDataCatalogRules.Match(requirement, _catalog?.Assets ?? []);
        await Task.CompletedTask;
    }

    private async Task BindAsync(ConsumerTestDataRequirement requirement, TestDataMatch match)
    {
        if (_api is null) return;
        _busy = true;
        try
        {
            var (_, error) = await _api.BindAsync(new TestDataUsageReference { AssetId = match.AssetId, Consumer = requirement.Consumer, Usage = requirement.Usage, RequirementId = requirement.Id });
            _actionStatus = error ?? $"{P.Consumer(requirement.Consumer)} now uses {match.Alias} ({requirement.Usage}). The consumer maps it to its own inputs.";
            if (error is null) { _matchesFor = null; await ReloadAsync(null); }
        }
        finally { _busy = false; }
    }

    // ── Deep-link requirement from a consumer ─────────────────────────────────────────────────────────────────────────────────────────

    private ConsumerTestDataRequirement? DeepLinkRequirement => RequestedType is { } type && Consumer is { Length: > 0 } consumer ? new()
    {
        Consumer = new TestDataConsumer { ConsumerType = ConsumerType is { Length: > 0 } ct ? ct : "Consumer", ConsumerId = consumer, DisplayName = ConsumerLabel },
        EnvironmentId = RequestEnvironment is { Length: > 0 } env ? env : null,
        Usage = In switch { "body" => "Request body", "path" => "Path parameter", "query" => "Query parameter", "variable" => "Variable", { Length: > 0 } other => other, _ => "Unspecified" },
        RequestedDataType = type, SchemaRef = Schema is { Length: > 0 } s ? s : null,
        RequestedFields = Variable is { Length: > 0 } v && In != "body" ? [v] : [],
        Description = Operation,
    } : null;

    private async Task<ConsumerTestDataRequirement?> RegisterDeepLinkAsync()
    {
        if (_api is null || DeepLinkRequirement is not { } requirement) return null;
        var (stored, error) = await _api.AddRequirementAsync(requirement);
        _requestStatus = error;
        return stored;
    }

    private async Task RegisterRequestAsync()
    {
        _busy = true;
        try
        {
            if (await RegisterDeepLinkAsync() is { } stored) { _requestStatus = $"Kept as an open request for {P.Consumer(stored.Consumer)}."; await ReloadAsync(null); }
        }
        finally { _busy = false; }
    }

    private async Task BindRequestAsync(TestDataMatch match)
    {
        _busy = true;
        try
        {
            if (await RegisterDeepLinkAsync() is not { } stored || _api is null) return;
            var (_, error) = await _api.BindAsync(new TestDataUsageReference { AssetId = match.AssetId, Consumer = stored.Consumer, Usage = stored.Usage, RequirementId = stored.Id });
            _requestStatus = error ?? $"{match.Alias} bound to this requirement. Map it to your inputs in {ConsumerLabel}.";
            await ReloadAsync(null);
        }
        finally { _busy = false; }
    }

    private static string Slug(string id) => new(id.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());

    // ── XML fixture auto-draft retry ──────────────────────────────────────────────────────────────────────────────────────────────────

    private bool _autoDraftBusy;

    /// <summary>Runs the import's automatic draft again for the same snapshot (no reimport), then reloads the catalog so the new draft is listed.</summary>
    private async Task RetryAutoDraftAsync(BirkNext.Web.Services.ProjectImport.ProjectImportSession import, Guid snapshot)
    {
        _autoDraftBusy = true;
        try
        {
            try { import.AutoDrafts = await XmlFixtureAutoDraft.RunAsync(Services, snapshot, import.Target == BirkNext.Web.Services.ProjectImport.ImportTarget.CurrentApplication); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            { import.AutoDrafts = [XmlFixtureAutoDraft.Failure($"The XML fixture draft could not run ({ex.GetType().Name}).")]; }
            await ReloadAsync(null);
        }
        finally { _autoDraftBusy = false; }
    }

    // ── Add data / Edit data (typed resources, saved as Draft versions) ─────────────────────────────────────────────────────────────

    private bool _editorOpen;
    private TestDataResourceView? _editorExisting;
    private string? _highlight;

    private void OpenAddData() { _editorExisting = null; _editorOpen = true; _actionStatus = null; }

    private async Task OpenResourceEditor(string alias)
    {
        if (_api is null) return;
        var (resource, error) = await _api.ResourceAsync(alias);
        if (resource is null) { _actionStatus = error ?? $"{alias} could not be read."; return; }
        _editorExisting = resource; _editorOpen = true; _actionStatus = null;
    }

    /// <summary>Back to the library: a saved resource is shown (filters cleared) and highlighted.</summary>
    private async Task EditorClosedAsync(string? alias)
    {
        var edited = _editorExisting is not null;
        _editorOpen = false; _editorExisting = null;
        if (alias is null) return;
        _highlight = alias; ClearFilters();
        _actionStatus = edited ? $"{alias}: new version saved as draft. The approved version (if any) stays in use until you approve this one." : $"{alias} saved as draft. Approve it before a consumer uses it.";
        await ReloadAsync(null);
    }

    /// <summary>History → Restore this version: the editor closes and the list shows the restored item with the message.</summary>
    private async Task VersionRestoredAsync((string Alias, string Message) restored)
    {
        _editorOpen = false; _editorExisting = null;
        _highlight = restored.Alias; ClearFilters();
        _actionStatus = $"{restored.Alias}: {restored.Message}";
        await ReloadAsync(null);
    }

    private async Task DuplicateAsync(string alias)
    {
        if (_api is null) return;
        var copy = $"{alias}-copy";
        for (var n = 2; _catalog?.Assets.Any(a => a.Alias == copy) == true && n < 100; n++) copy = $"{alias}-copy-{n}";
        var (result, error) = await _api.DuplicateResourceAsync(alias, copy);
        if (result is { Saved: true }) { _highlight = copy; ClearFilters(); _actionStatus = $"{alias} duplicated as {copy} (draft; approval is not copied). The copy is your own data."; await ReloadAsync(null); }
        else _actionStatus = result?.Message ?? error;
    }

    private void OpenXmlEditor()
    {
        _editorOpen = false;
        (Services.GetService(typeof(NavigationManager)) as NavigationManager)?.NavigateTo("test-data?section=messages&create=xml");
    }

    // ── Asset lifecycle dialog (Edit, View usages, Delete, Replace references) ─────────────────────────────────────────────────────────

    private TestDataAssetSummary? _dialogFor;
    private TestDataAssetDialog.Mode _dialogMode;
    private string? _returnFocus;

    private void OpenDialog(TestDataAssetSummary asset, TestDataAssetDialog.Mode mode)
    {
        _dialogFor = asset; _dialogMode = mode;
        // Delete is chosen in the row's «…» menu, so focus returns to that menu's button.
        _returnFocus = mode == TestDataAssetDialog.Mode.Delete ? MenuButtonId(asset) : $"td-edit-{Slug(asset.Id)}";
    }

    // ── Row «…» menu (Duplicate, Deprecate, Delete: the shared OverflowMenu) ─────────────────────────────────────────────────────────

    private static string MenuButtonId(TestDataAssetSummary asset) => $"td-more-{Slug(asset.Id)}";

    /// <summary>A menu choice that stays on the row (Duplicate, Deprecate): focus goes back to the row's menu button, then the action runs.</summary>
    private async Task MenuChoiceAsync(TestDataAssetSummary asset, Func<Task> action)
    {
        try { await JS.InvokeVoidAsync("birknextFocusElement", MenuButtonId(asset)); }
        catch (JSException) { } catch (InvalidOperationException) { }
        await action();
    }

    /// <summary>Closes the dialog, announces its outcome (null = cancelled), reloads the catalog and returns focus to the row (when it still exists).</summary>
    private async Task DialogClosedAsync(string? message)
    {
        _dialogFor = null;
        if (message is not null) { _actionStatus = message; _rowStatus = null; await ReloadAsync(null); }
        StateHasChanged();
        if (_returnFocus is { } id)
        {
            try { await JS.InvokeVoidAsync("birknextFocusElement", message is not null && _catalog?.Assets.All(a => id != $"td-edit-{Slug(a.Id)}" && id != MenuButtonId(a)) == true ? "td-assets-heading" : id); }
            catch (JSException) { } catch (InvalidOperationException) { }
        }
    }
}
