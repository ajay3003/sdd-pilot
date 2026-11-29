using System.Net;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Round 10: an environment without a binding is a normal state — the server answers 204 (not a 404, which the browser logged as a console error)
/// and the client reads it as "not bound", without an error.
/// </summary>
public sealed class EnvironmentBindingClientTests
{
    private sealed class Answer(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }

    private static ManualTestRunsApiService Client(HttpStatusCode status) => new(new HttpClient(new Answer(status)) { BaseAddress = new Uri("http://localhost/") });

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.NotFound)] // an older backend
    public async Task An_unbound_environment_reads_as_not_bound_without_an_error(HttpStatusCode status)
    {
        var (binding, error) = await Client(status).EnvironmentBindingAsync("dev");
        binding.Should().BeNull();
        error.Should().BeNull();
    }

    [Fact]
    public async Task A_server_error_is_reported()
    {
        var (binding, error) = await Client(HttpStatusCode.InternalServerError).EnvironmentBindingAsync("dev");
        binding.Should().BeNull();
        error.Should().Contain("500");
    }
}
