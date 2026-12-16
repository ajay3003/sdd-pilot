using System.Text.RegularExpressions;
using BirkNext.RuntimeAuthentication;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.SignIn;

/// <summary>
/// 2026-12-14 architecture guard (user: «Build common engine»): only the common sign-in engine (Services/SignIn/) builds Authorization headers
/// for the Target Environment, reads the proxy token store or the unattended / service credential stores. Every other Authorization header is
/// a tool's OWN integration credential and is allow-listed with its reason. The capability texts are derived, never hand-written per page.
/// </summary>
public sealed class RuntimeSignInEngineGuardTests
{
    private static readonly string Api = BirkNext.Api.Tests.Infrastructure.SourceTree.Ai("backend", "BirkNext.Api");

    /// <summary>A tool's own integration credential (not the Target Environment's sign-in), with why it is allowed.</summary>
    private static readonly Dictionary<string, string> OwnIntegrationCredentials = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Services/AltinnTesting/"] = "Altinn test tokens (Altinn's own token service for the IQR Altinn pack), not the application's sign-in",
        ["Services/AzureEnvironment/AzureManagementClient.cs"] = "Azure Resource Manager with the operator's Azure credential",
        ["Services/DeliveryReporting/AzureDevOps"] = "Azure DevOps PAT for delivery reporting",
        ["Services/DependencyReview/AutomationAndDeploymentEvidence"] = "Azure DevOps PAT for pipeline evidence",
        ["Services/ImplementationTraceability/"] = "Azure DevOps PAT for traceability",
        ["Services/Integrations/"] = "IQR integration packs use their own configured service credentials (RuntimeCredentialKind.OwnServiceCredentials)",
        ["Services/PipelineReview/"] = "Azure DevOps PAT for pipeline review",
        ["Services/StoryClosure/"] = "Azure DevOps PAT for story closure",
        ["Services/SecurityClassification/ClassificationLiveProbe"] = "a per-run token the tester pastes for one live probe; never stored",
        ["Services/IntegrationJourneys/Packs/SkoleNaervaer/SkoleNaervaerLocalPeriodLock"] = "local stand-in only (loopback)",
        ["Services/SourceControl/GitHub/GitHubApiClient.cs"] = "GitHub's own read-only API credential, not the Target Environment's sign-in",
    };

    private static IEnumerable<(string Full, string Rel)> Sources() =>
        Directory.GetFiles(Api, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Full: f, Rel: Path.GetRelativePath(Api, f).Replace('\\', '/')))
            .Where(f => !f.Rel.StartsWith("obj/") && !f.Rel.StartsWith("bin/") && !f.Rel.StartsWith("Services/SignIn/"));

    [Fact]
    public void Only_the_engine_reads_the_sign_in_stores()
    {
        // Controllers configure the stores (save / list / forget credentials, validate the unattended login); they never sign a request.
        var forbidden = new Regex(@"ITransientCredentialSink|\bUnattendedApiTokenProvider\b|\bIUnattendedApiTokens\b|\.ReadSecret\(|\bTryLease\(|\bTryApply\(|ExecutionCredentialResolver\s*\(|\bApiServiceCredentialStore\b");
        var offenders = Sources()
            .Where(f => !f.Rel.StartsWith("Controllers/") && f.Rel != "Program.cs")
            .Where(f => forbidden.IsMatch(File.ReadAllText(f.Full)))
            .Select(f => f.Rel).ToList();
        offenders.Should().BeEmpty("services sign in through RuntimeSignInEngine (Services/SignIn/) only");
    }

    /// <summary>Known gaps 2026-12-14 (FQR onto the engine): who may use the unattended browser login directly, with why.</summary>
    private static readonly Dictionary<string, string> UnattendedLoginOwners = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Services/BrowserAuthentication/"] = "the unattended login itself (store, runner, validation)",
        ["Controllers/BrowserAuthenticationController.cs"] = "the settings controller: save, validate, switch the unattended login",
        ["Program.cs"] = "DI registration only",
    };

    [Fact]
    public void Only_the_engine_takes_unattended_browser_sessions_from_the_unattended_login()
    {
        // Frontend Quality Review (Browser Runtime, Accessibility) gets its session from RuntimeBrowserSessions (Services/SignIn/), like every tool.
        var direct = new Regex(@"\bUnattendedLoginService\b");
        var offenders = Sources()
            .Where(f => !UnattendedLoginOwners.Keys.Any(k => f.Rel.StartsWith(k, StringComparison.OrdinalIgnoreCase)))
            .Where(f => direct.IsMatch(File.ReadAllText(f.Full)))
            .Select(f => f.Rel).ToList();
        offenders.Should().BeEmpty("browser sessions for a tool come from the sign-in engine's browser-session part (RuntimeBrowserSessions)");
    }

    [Fact]
    public void No_service_builds_an_authorization_header_outside_the_engine_unless_it_is_its_own_integration_credential()
    {
        var header = new Regex(@"Headers\.Authorization\s*=|AuthenticationHeaderValue\(\s*""Bearer""");
        var offenders = Sources()
            .Where(f => !OwnIntegrationCredentials.Keys.Any(k => f.Rel.StartsWith(k, StringComparison.OrdinalIgnoreCase)))
            .Where(f => header.IsMatch(File.ReadAllText(f.Full)))
            .Select(f => f.Rel).ToList();
        offenders.Should().BeEmpty("the Target Environment's sign-in is applied only by RuntimeSignInEngine; add a tool's own credential to the allow-list with its reason");
    }

    [Fact]
    public void No_hand_written_unsupported_unattended_texts_remain()
    {
        var root = BirkNext.Api.Tests.Infrastructure.SourceTree.Ai();
        var outdated = new[]
        {
            "produces a browser session, not API credentials",
            "Unattended login is not supported for authenticated API checks",
            "Unattended login is not supported for",
            "not API credentials",
        };
        var files = new[] { Path.Combine(root, "backend", "BirkNext.Api"), Path.Combine(root, "frontend", "BirkNext.Web"), Path.Combine(root, "shared") }
            .SelectMany(d => Directory.GetFiles(d, "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".razor")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
        var offenders = files.SelectMany(f => outdated.Where(t => File.ReadAllText(f).Contains(t)).Select(t => $"{Path.GetFileName(f)}: «{t}»")).ToList();
        offenders.Should().BeEmpty("unattended support is computed by RuntimeSignInCapabilities from the engine, never written per page");
    }

    [Fact]
    public void The_capability_matrix_is_derived_from_the_credential_kind()
    {
        foreach (var op in RuntimeAuthenticationCatalog.All)
        {
            op.Unattended.Should().Be(RuntimeSignInCapabilities.Support(op.Credential, RuntimeAuthenticationMode.Unattended), op.Key);
            op.Attended.Should().Be(RuntimeSignInCapabilities.Support(op.Credential, RuntimeAuthenticationMode.Attended), op.Key);
        }
        var byKey = RuntimeAuthenticationCatalog.All.ToDictionary(o => o.Key);
        byKey[RuntimeAuthenticationCatalog.ApiAuthenticatedChecks].Unattended.Should().Be(RuntimeAuthenticationSupport.Supported);
        byKey[RuntimeAuthenticationCatalog.PerformanceK6].Unattended.Should().Be(RuntimeAuthenticationSupport.Supported);
        byKey[RuntimeAuthenticationCatalog.CriticalE2EBrowser].Unattended.Should().Be(RuntimeAuthenticationSupport.Unsupported);
        byKey[RuntimeAuthenticationCatalog.CriticalE2EBrowser].UnattendedLimitation.Should().StartWith("Not implemented yet");
        RuntimeAuthenticationCatalog.All.Where(o => o.Credential == RuntimeCredentialKind.ObservesPerson)
            .Should().NotBeEmpty().And.OnlyContain(o => o.Unattended == RuntimeAuthenticationSupport.NotApplicable, "Discovery needs a person");
        RuntimeAuthenticationCatalog.All.Where(o => o.Credential == RuntimeCredentialKind.OwnServiceCredentials)
            .Should().NotBeEmpty().And.OnlyContain(o => o.Unattended == RuntimeAuthenticationSupport.NotApplicable, "IQR uses its own service credentials");
    }
}
