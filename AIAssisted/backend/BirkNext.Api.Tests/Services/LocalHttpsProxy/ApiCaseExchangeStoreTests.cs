using BirkNext.Api.Services.ApiQuality;
using BirkNext.LocalHttpsProxy;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>2026-12-10 (user: «where is request and response in Automated testplans tab»): a case run's request and response survive a restart.</summary>
public sealed class ApiCaseExchangeStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-exchange-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_kept_exchange_is_found_after_a_restart_and_only_for_its_environment()
    {
        var call = new ObservedCall { Id = "run-1", Method = "GET", Url = "https://m2lbqa.bufetat.no/api/skole/v1/x", StatusCode = 404,
            ResponseBody = new ObservedBody { Text = "{\"error\":\"not found\"}" } };
        new ApiCaseExchangeStore(_dir).Add("qa", call);

        var afterRestart = new ApiCaseExchangeStore(_dir);
        afterRestart.Find("qa", "run-1")!.ResponseBody!.Text.Should().Contain("not found");
        afterRestart.Find("dev", "run-1").Should().BeNull("another environment never sees it");
        new ApiCaseExchangeStore().Find("qa", "run-1").Should().BeNull("without a folder it is memory only");
    }

    [Fact]
    public void Only_the_newest_200_are_kept()
    {
        var store = new ApiCaseExchangeStore(_dir);
        for (var i = 0; i < 205; i++) store.Add("qa", new ObservedCall { Id = $"c{i}" });
        var reread = new ApiCaseExchangeStore(_dir);
        reread.Find("qa", "c204").Should().NotBeNull();
        reread.Find("qa", "c4").Should().BeNull();
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }
}
