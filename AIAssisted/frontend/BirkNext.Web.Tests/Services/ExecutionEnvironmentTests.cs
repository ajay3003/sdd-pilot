using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Services;

/// <summary>V4 round 9: an execution write only NAMES the active environment (the server validates it against the explicitly configured binding).</summary>
public sealed class ExecutionEnvironmentTests
{
    private readonly ActiveTargetEnvironmentTests.Storage _js = new();
    private readonly FrontendAnalysisSettingsService _settings = new();

    public ExecutionEnvironmentTests() => _settings.LoadAsync(_js).GetAwaiter().GetResult();

    private IServiceProvider Services() => new ServiceCollection().AddSingleton<IFrontendAnalysisSettingsService>(_settings).BuildServiceProvider();

    [Fact]
    public void The_active_environment_is_named()
    {
        _settings.SelectActiveProfile("dev");
        ExecutionEnvironment.ActiveId(Services()).Should().Be("dev");
    }

    [Fact]
    public void Without_an_active_environment_none_is_named()
    {
        _settings.Settings.ActiveProfileId = null;
        ExecutionEnvironment.ActiveId(Services()).Should().BeNull("the server then refuses a write for a plan of a source version, with guidance");
        ExecutionEnvironment.ActiveId(new ServiceCollection().BuildServiceProvider()).Should().BeNull();
    }
}
