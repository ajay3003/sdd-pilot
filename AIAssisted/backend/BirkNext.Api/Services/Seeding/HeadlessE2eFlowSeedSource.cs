using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.Seeding;

namespace BirkNext.Api.Services.Seeding;

/// <summary>
/// 2026-12-14 Headless E2E phase 2: the flows BirkNext ships for Headless E2E › Testflyter («Barneprofil»), under the one seeding rule. Added once when
/// the flows are first read (add missing only), editable and deletable like a flow made from saved calls; a delete stays deleted until «Restore
/// missing»; «Reset to default» puts BirkNext's flows back, approved as shipped, and keeps the flows a person made.
/// </summary>
public sealed class HeadlessE2eFlowSeedSource(HeadlessE2eStore store, TimeProvider? clock = null) : ISeedSource
{
    public const string Key = "flows";
    public string Id => SeedSources.HeadlessE2eFlows;

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    public Task<int> EnsureAsync(SeedScope scope, CancellationToken ct) => Task.FromResult(HeadlessE2eFlowSeeds.Ensure(store, Now));

    public Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        HeadlessE2eFlowSeeds.Ensure(store, Now);
        var state = store.Read();
        return Task.FromResult<IReadOnlyList<SeedSet>>([new SeedSet(Id, Key, "Headless E2E flows", "Headless E2E", "Seeded when Headless E2E › Testflyter is first opened", SeedScopeKind.Global,
            "/headless-e2e/flows", "Flows you made from saved calls are kept.")
        {
            Items = HeadlessE2eFlowSeeds.All.Count,
            Missing = HeadlessE2eFlowSeeds.Missing(state),
            Edited = HeadlessE2eFlowSeeds.Edited(state),
            TriggerNorwegian = "Legges inn første gang Headless E2E › Testflyter åpnes",
            KeptOnResetNorwegian = "Testflytene du har laget fra lagrede kall, beholdes.",
        }]);
    }

    public Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (key != Key) return Task.FromResult<SeedActionResult?>(null);
        if (action == SeedAction.RestoreMissing)
        {
            var added = HeadlessE2eFlowSeeds.RestoreMissing(store, Now);
            return Task.FromResult<SeedActionResult?>(new(Id, key, action, added, added == 0 ? "Nothing was missing." : $"Added back {added} seeded flow{(added == 1 ? "" : "s")}."));
        }
        var reset = HeadlessE2eFlowSeeds.Reset(store, Now);
        return Task.FromResult<SeedActionResult?>(new(Id, key, action, reset, $"BirkNext's {reset} flow{(reset == 1 ? "" : "s")} again, approved as shipped; your own flows are kept."));
    }
}
