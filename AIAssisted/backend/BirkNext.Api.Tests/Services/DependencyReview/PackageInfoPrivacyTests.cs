using System.Net;
using BirkNext.Api.Services.DependencyReview;
using FluentAssertions;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;

namespace BirkNext.Api.Tests.Services.DependencyReview;

/// <summary>2026-12-08 (real-data check: Buf.Meldingsutveksler.* reached nuget.org): what is never sent to nuget.org — the organisation's name
/// families by default, and a family nuget.org did not know — and the order «update all» asks in, so a private family is learned from one name.</summary>
public sealed class PackageInfoPrivacyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "birknext-pkginfo-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _asked = [];

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private PackageInfoService Service()
    {
        Directory.CreateDirectory(_root);
        var http = new HttpClient(new Recorder(_asked));
        return new PackageInfoService(http, new HostingEnvironment { ContentRootPath = _root }, Options.Create(new DependencyHealthOptions()));
    }

    [Fact]
    public void The_organisations_name_families_are_never_sent_by_default()
    {
        var service = Service();

        service.NotSentBecause("Buf.Meldingsutveksler.Common", []).Should().Contain("Buf.*");
        service.NotSentBecause("Bufdir.Felles", []).Should().Contain("Bufdir.*");
        service.NotSentBecause("Serilog", []).Should().BeNull();
    }

    [Fact]
    public async Task A_family_nuget_org_did_not_know_is_not_sent_again_but_a_public_family_still_is()
    {
        var service = Service();
        service.SaveSettings(new BirkNext.Dependencies.PackageInfoSettings { NeverSendPatterns = [] });

        (await service.RefreshAsync("Contoso.Internal.Bus", [])).State.Should().Be(BirkNext.Dependencies.PackageInfoState.NotFound);
        (await service.RefreshAsync("Microsoft.Internal.Missing", [])).State.Should().Be(BirkNext.Dependencies.PackageInfoState.NotFound);

        service.NotSentBecause("Contoso.Internal.Common", []).Should().Contain("Contoso.*", "a sibling of a package nuget.org did not know is private");
        service.NotSentBecause("Microsoft.Extensions.Http", []).Should().BeNull("a missing Microsoft.X never hides Microsoft.*");
        _asked.Should().HaveCount(2);
    }

    [Fact]
    public void Update_all_asks_one_package_per_unknown_family_first()
    {
        var (probes, others) = PackageInfoService.SendOrder(
            ["Buf.A", "Buf.B", "Buf.C", "Microsoft.X", "Microsoft.Y", "Serilog", "Contoso.Only"]);

        probes.Should().Equal("Buf.A");
        others.Should().Equal("Buf.B", "Buf.C", "Microsoft.X", "Microsoft.Y", "Serilog", "Contoso.Only");
    }

    private sealed class Recorder(List<string> asked) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (asked) asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
