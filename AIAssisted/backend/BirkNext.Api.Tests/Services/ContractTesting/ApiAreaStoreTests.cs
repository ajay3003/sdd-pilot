using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.ExecutionEvidence;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.ContractTesting;

/// <summary>
/// 2026-12-11 (user: «We need all areas...connected kind...also add areas that are not supported, user should get message not supported»): the API
/// areas BirkNext seeds per Target Environment (sign-in kind, app role, supported or not) and the state each shows.
/// </summary>
public sealed class ApiAreaStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "birknext-api-areas-" + Guid.NewGuid().ToString("N"));
    private readonly ApiAreaStore _store;
    private readonly ApiServiceCredentialStore _credentials;
    private static ApiAreaSeed M2lb => ApiAreaCatalog.Find("m2lb-api-areas")!;

    public ApiAreaStoreTests()
    {
        _store = new ApiAreaStore(_directory);
        _credentials = new ApiServiceCredentialStore(_directory);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void The_M2LB_seed_has_every_area_with_its_kind_and_says_why_the_unsupported_ones_are_not_supported()
    {
        var seed = M2lb;
        seed.Matches(null, ["M2LB/SkoleService/x.csproj", "M2LB/AutorisasjonService/x.csproj", "M2LB/MeldingsutvekslerReceiver/x.csproj", "M2LB/PersonService/x.csproj",
            "M2LB/HendelseService/x.csproj", "M2LB/TjenesteService/x.csproj"]).Should().BeTrue();
        seed.Matches("m2lb", []).Should().BeTrue();
        seed.Matches("other", ["X/SkoleService/x.csproj"]).Should().BeFalse();

        var byArea = seed.Areas.ToDictionary(a => a.Area);
        byArea["/api/skole/v1/utdanning"].Should().Match<ApiAreaDefinition>(a => a.SignIn == ApiAreaSignIn.ClientCredentials && a.Role == "Utdanning.Write" && a.Supported);
        byArea["/api/skole/graphql"].SignIn.Should().Be(ApiAreaSignIn.Person);
        byArea["/api/person/v1/ingest"].Should().Match<ApiAreaDefinition>(a => a.SignIn == ApiAreaSignIn.ApiKey && a.Header == "X-Api-Key" && !a.Supported);
        byArea["/scim/v2"].Supported.Should().BeFalse();
        seed.Areas.Where(a => !a.Supported).Should().OnlyContain(a => a.NotSupportedReason!.Length > 20);
        seed.Areas.Select(a => a.SignIn).Distinct().Should().BeEquivalentTo([ApiAreaSignIn.Person, ApiAreaSignIn.ClientCredentials, ApiAreaSignIn.ApiKey, ApiAreaSignIn.None]);
        seed.Areas.Should().NotContain(a => (a.Scope ?? "").Contains("secret", StringComparison.OrdinalIgnoreCase), "a seed never holds a secret");
    }

    [Fact]
    public void The_seed_is_applied_once_per_environment_and_a_removed_area_stays_removed_until_restore()
    {
        _store.Ensure("qa", M2lb).Should().Be(M2lb.Areas.Count);
        _store.Remove("qa", "/scim/v2").Should().BeTrue();
        _store.Ensure("qa", M2lb).Should().Be(0, "a seed is applied once");
        _store.Areas("qa").Should().NotContain(a => a.Area == "/scim/v2");
        _store.SeedState("qa", M2lb).Missing.Should().Be(1);

        _store.RestoreMissing("qa", M2lb).Should().Be(1);
        _store.Areas("qa").Should().Contain(a => a.Area == "/scim/v2");
        _store.Areas("dev").Should().BeEmpty("each environment gets its own areas");
    }

    [Fact]
    public void Reset_to_default_puts_BirkNexts_values_back_and_keeps_an_area_a_person_added()
    {
        _store.Ensure("qa", M2lb);
        _store.Save("qa", new ApiAreaDefinition { Area = "/api/skole/v1/utdanning", Name = "Changed", SignIn = ApiAreaSignIn.Person }).Error.Should().BeNull();
        _store.Save("qa", new ApiAreaDefinition { Area = "/api/egen", Name = "Own API", SignIn = ApiAreaSignIn.ApiKey }).Error.Should().BeNull();
        _store.Areas("qa").Single(a => a.Area == "/api/skole/v1/utdanning").Edited.Should().BeTrue();
        _store.SeedState("qa", M2lb).Edited.Should().Be(1);

        _store.ResetToDefault("qa", M2lb);

        _store.Areas("qa").Single(a => a.Area == "/api/skole/v1/utdanning").Should().Match<ApiAreaDefinition>(a => a.SignIn == ApiAreaSignIn.ClientCredentials && !a.Edited);
        _store.Areas("qa").Should().Contain(a => a.Area == "/api/egen" && a.SeedKey == null);
        _store.Save("qa", new ApiAreaDefinition { Area = "/x", Name = "X", Supported = false }).Error.Should().Contain("not supported");
    }

    [Fact]
    public void Each_area_says_whether_it_uses_your_sign_in_is_ready_needs_a_credential_or_is_not_supported()
    {
        _store.Ensure("qa", M2lb);
        var before = _store.Status("qa", _credentials).ToDictionary(s => s.Definition.Area);
        before["/api/skole/graphql"].State.Should().Be(ApiAreaState.UsesYourSignIn);
        before["/api/versions"].State.Should().Be(ApiAreaState.NoSignIn);
        before["/api/skole/v1/utdanning"].State.Should().Be(ApiAreaState.NeedsCredential);
        before["/api/skole/v1/utdanning"].Message.Should().Contain("Utdanning.Write").And.Contain("API credentials");
        before["/api/person/v1/internal/barn"].State.Should().Be(ApiAreaState.NotSupported);
        before["/api/person/v1/internal/barn"].Message.Should().StartWith("Not supported: Barn lookup (machine) (/api/person/v1/internal/barn).");

        _credentials.Save(new() { EnvironmentId = "qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Key", Secret = "k", ApiArea = "/api/skole/v1/utdanning" }, DateTimeOffset.UtcNow)
            .Error.Should().BeNull();
        _store.Status("qa", _credentials).Single(s => s.Definition.Area == "/api/skole/v1/utdanning").State.Should().Be(ApiAreaState.Ready);
    }

    [Fact]
    public void The_most_specific_area_wins()
    {
        _store.Ensure("qa", M2lb);
        _store.For("qa", "https://h/api/person/v1/ingest/metrics?periods=24")!.Area.Should().Be("/api/person/v1/ingest/metrics");
        _store.For("qa", "https://h/api/person/v1/ingest/persons")!.Supported.Should().BeFalse();
        _store.For("qa", "https://h/api/autorisasjon/graphql/")!.Area.Should().Be("/api/autorisasjon");
        _store.For("qa", "https://h/api/unknown").Should().BeNull();
    }
}
