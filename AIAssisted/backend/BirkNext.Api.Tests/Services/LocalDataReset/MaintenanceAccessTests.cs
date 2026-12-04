using BirkNext.Api.Controllers;
using BirkNext.Api.Data;
using BirkNext.Api.Models.Admin;
using BirkNext.Api.Services;
using BirkNext.Api.Services.LocalDataReset;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace BirkNext.Api.Tests.Services.LocalDataReset;

/// <summary>
/// System Settings → Maintenance as a safety catch (2026-12-04; no sign-in, so it prevents accidents rather than locking): off by default outside
/// Development; switched on only with the word MAINTENANCE; the reset endpoints refuse while it is off; it switches itself off after its time limit
/// and after a reset.
/// </summary>
public sealed class MaintenanceAccessTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("bn-maint-").FullName;
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Clock _clock = new();

    public void Dispose() { _db.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static IConfiguration Config(bool? on = null, int? minutes = null) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["FeatureVisibility:Maintenance"] = on?.ToString(), [MaintenanceAccess.MinutesSetting] = minutes?.ToString(),
    }).Build();

    private MaintenanceAccess Access(IConfiguration config, string environment = "Production")
    {
        var env = new Mock<IHostEnvironment>();
        env.SetupGet(e => e.EnvironmentName).Returns(environment);
        return new MaintenanceAccess(config, env.Object, _dir, _clock);
    }

    [Fact]
    public void Maintenance_is_off_by_default_and_on_by_default_only_for_developers()
    {
        Access(Config()).Current().Should().Match<MaintenanceAccess.State>(s => !s.On && s.Reason.Contains("Feature Visibility") && s.Reason.Contains("MAINTENANCE"));
        Access(Config(), "Development").Current().On.Should().BeTrue("developers reset their own data");
        Access(Config(on: false), "Development").Current().On.Should().BeFalse("an explicit off wins, also for developers");
    }

    [Fact]
    public void Switched_on_it_is_open_for_its_time_limit_then_switches_itself_off_and_a_reset_closes_it()
    {
        var access = Access(Config(on: true));
        access.Current().On.Should().BeFalse("switched on in the configuration only: it must be opened in System Settings");

        access.Open("local-session:loopback");
        var open = access.Current();
        (open.On, open.OpenUntil).Should().Be((true, _clock.Now.AddMinutes(MaintenanceAccess.DefaultMinutes)));

        _clock.Now = _clock.Now.AddMinutes(MaintenanceAccess.DefaultMinutes);
        access.Current().Should().Match<MaintenanceAccess.State>(s => !s.On && s.Reason.Contains("after 60 minutes"));

        access.Open("local-session:loopback");
        access.Close("after a reset");
        access.Current().Should().Match<MaintenanceAccess.State>(s => !s.On && s.Reason.Contains("after a reset"));

        var unlimited = Access(Config(on: true, minutes: 0));
        unlimited.Open("x");
        _clock.Now = _clock.Now.AddDays(3);
        unlimited.Current().Should().Match<MaintenanceAccess.State>(s => s.On && s.OpenUntil == null, "0 minutes = no time limit");
    }

    private AdminService Admin(MaintenanceAccess access)
    {
        var env = new Mock<IWebHostEnvironment>();
        env.SetupGet(e => e.EnvironmentName).Returns("Production");
        env.SetupGet(e => e.ContentRootPath).Returns(_dir);
        return new AdminService(Config(), env.Object, _db, NullLogger<AdminService>.Instance, maintenance: access);
    }

    [Fact]
    public void Switching_Maintenance_on_needs_the_word_MAINTENANCE_and_switching_it_off_does_not()
    {
        var admin = Admin(Access(Config()));
        SaveSettingsRequest On(string? word) => new() { FeatureVisibility = new() { ["Maintenance"] = true }, MaintenanceConfirmation = word };

        admin.ValidateSettingsUpdate(On(null)).Should().Match<(bool Valid, string Error)>(r => !r.Valid && r.Error.Contains("Type MAINTENANCE"));
        admin.ValidateSettingsUpdate(On("maintenance")).Valid.Should().BeFalse("the word is exact");
        admin.ValidateSettingsUpdate(On(" MAINTENANCE ")).Valid.Should().BeTrue();
        admin.ValidateSettingsUpdate(new SaveSettingsRequest { FeatureVisibility = new() { ["Maintenance"] = false } }).Valid.Should().BeTrue();

        admin.BuildFeatureVisibility().Should().Match<FeatureVisibilityInfo>(f => !f.Maintenance && f.MaintenanceReason!.Contains("Feature Visibility"));
        admin.BuildEditableSettings().FeatureVisibility.Advanced.Single(e => e.Key == "Maintenance").Value.Should().BeFalse("System Settings shows what is in force");
    }

    [Fact]
    public async Task The_reset_endpoints_refuse_while_Maintenance_is_off_so_a_hidden_page_by_its_address_cannot_reset()
    {
        var access = Access(Config());
        var services = new ServiceCollection().AddSingleton(access).BuildServiceProvider();
        var controller = new AdminController(Admin(access), null!, null!) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services } } };

        var reset = await controller.DataReset(new BirkNext.Maintenance.DataResetRequest(BirkNext.Maintenance.DataResetMode.FullIncludingProtected, "RESET EVERYTHING"), default);
        var refused = reset.Should().BeOfType<ObjectResult>().Subject;
        refused.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        refused.Value.Should().BeOfType<BirkNext.Maintenance.DataResetResult>().Which.Should().Match<BirkNext.Maintenance.DataResetResult>(r => r.Status == "Refused" && r.Message.Contains("Feature Visibility"));

        (await controller.DataResetPlan(BirkNext.Maintenance.DataResetMode.FullIncludingProtected, default)).Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
        (await controller.ResetLocalDatabase(new ResetDatabaseRequest { Confirmation = "RESET" })).Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
    }
}
