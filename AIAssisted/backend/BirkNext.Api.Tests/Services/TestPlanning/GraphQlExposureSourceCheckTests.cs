using System.IO.Compression;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.RuntimeSecurity;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>2026-12-09 (US 52854 step 3): the GraphQL exposure source check, against M2LB-shaped source. A setting that takes a flag is followed to the
/// call that sets it; «Not found» means not restricted explicitly, never «off».</summary>
public sealed class GraphQlExposureSourceCheckTests
{
    private const string PersonProgram = """
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddPersonGraphQL(allowIntrospection: builder.Environment.IsLocal());
        var app = builder.Build();
        app.MapGraphQL().WithOptions(o => o.Tool.Enable = app.Environment.IsLocal()).RequireAuthorization("AuthenticatedUser");
        app.Run();
        """;

    private const string PersonGraphQl = """
        public static class GraphQLExtensions
        {
            public static IRequestExecutorBuilder AddPersonGraphQL(this IServiceCollection services, bool allowIntrospection = false)
                => services.AddGraphQLServer()
                    .AddQueryType<Query>()
                    .DisableIntrospection(!allowIntrospection);
        }
        """;

    private const string SkoleProgram = """
        var builder = WebApplication.CreateBuilder(args);
        var isLocal = builder.Environment.IsLocal();
        builder.Services.AddSkoleGraphQL(isLocal);
        var app = builder.Build();
        app.MapGraphQL("/graphql").WithOptions(o => o.Tool.Enable = isLocal).RequireAuthorization();
        """;

    private const string SkoleGraphQl = """
        public static IRequestExecutorBuilder AddSkoleGraphQL(this IServiceCollection services, bool allowIntrospection = false)
        {
            return services.AddGraphQLServer().DisableIntrospection(!allowIntrospection);
        }
        """;

    private const string DevProgram = """
        var app = builder.Build();
        app.MapGraphQL().WithOptions(new GraphQLServerOptions { Tool = { Enable = app.Environment.IsDevelopment() }, EnableSchemaRequests = true });
        """;

    private static GraphQlExposureSourceResult Read(params (string Path, string Content)[] files) =>
        GraphQlExposureSourceCheck.Read("import-1", "M2LB (11).zip", files, DateTimeOffset.UnixEpoch);

    [Fact]
    public void Follows_flags_to_Program_cs_and_reads_each_tool_per_module()
    {
        var result = Read(
            ("M2LB/src/M2LB.PersonService.Api/M2LB.PersonService.Api.csproj", "<Project />"),
            ("M2LB/src/M2LB.PersonService.Api/Program.cs", PersonProgram),
            ("M2LB/src/M2LB.PersonService.Api/Extensions/GraphQLExtensions.cs", PersonGraphQl),
            ("M2LB/src/M2LB.SkoleService.Api/M2LB.SkoleService.Api.csproj", "<Project />"),
            ("M2LB/src/M2LB.SkoleService.Api/Program.cs", SkoleProgram),
            ("M2LB/src/M2LB.SkoleService.Api/GraphQL/GraphQLSetup.cs", SkoleGraphQl),
            ("M2LB/src/M2LB.DevService.Api/M2LB.DevService.Api.csproj", "<Project />"),
            ("M2LB/src/M2LB.DevService.Api/Program.cs", DevProgram),
            ("M2LB/tests/M2LB.PersonService.Tests/M2LB.PersonService.Tests.csproj", "<Project />"),
            ("M2LB/tests/M2LB.PersonService.Tests/Host.cs", "app.MapGraphQL().WithOptions(o => o.Tool.Enable = true);"));

        result.Modules.Select(m => m.Module).Should().Equal("M2LB.DevService.Api", "M2LB.PersonService.Api", "M2LB.SkoleService.Api");

        var person = result.Modules.Single(m => m.Module == "M2LB.PersonService.Api");
        person.EndpointFile.Should().EndWith("M2LB.PersonService.Api/Program.cs");
        person.EndpointLine.Should().Be(4);
        person.Setting(GraphQlSourceTool.Nitro).Restriction.Should().Be(GraphQlSourceRestriction.RestrictedToLocal);
        person.Setting(GraphQlSourceTool.Nitro).EnvironmentCheck.Should().Be("IsLocal()");
        var introspection = person.Setting(GraphQlSourceTool.Introspection);
        introspection.Restriction.Should().Be(GraphQlSourceRestriction.RestrictedToLocal);
        introspection.File.Should().EndWith("GraphQLExtensions.cs");
        introspection.SetAt.Should().Be("Program.cs:2 AddPersonGraphQL(…)");
        person.Setting(GraphQlSourceTool.SchemaDownload).Restriction.Should().Be(GraphQlSourceRestriction.NotFound);

        var skole = result.Modules.Single(m => m.Module == "M2LB.SkoleService.Api");
        skole.Setting(GraphQlSourceTool.Nitro).Restriction.Should().Be(GraphQlSourceRestriction.RestrictedToLocal);   // var isLocal = …IsLocal()
        skole.Setting(GraphQlSourceTool.Introspection).Restriction.Should().Be(GraphQlSourceRestriction.RestrictedToLocal);   // positional argument

        var dev = result.Modules.Single(m => m.Module == "M2LB.DevService.Api");
        dev.Setting(GraphQlSourceTool.Nitro).Restriction.Should().Be(GraphQlSourceRestriction.Development);
        dev.Setting(GraphQlSourceTool.SchemaDownload).Restriction.Should().Be(GraphQlSourceRestriction.OnOutsideLocal);
        dev.Setting(GraphQlSourceTool.Introspection).Restriction.Should().Be(GraphQlSourceRestriction.NotFound);
    }

    [Fact]
    public void Unknown_flags_are_unclear_and_an_import_without_GraphQL_says_so()
    {
        var unclear = Read(("Svc/Svc.Api/Svc.Api.csproj", "<Project />"),
            ("Svc/Svc.Api/Program.cs", "app.MapGraphQL().WithOptions(o => o.Tool.Enable = settings.ShowTool);\nservices.AddGraphQLServer().DisableIntrospection(Config.Off);"));
        var m = unclear.Modules.Single();
        m.Setting(GraphQlSourceTool.Nitro).Restriction.Should().Be(GraphQlSourceRestriction.Unclear);
        m.Setting(GraphQlSourceTool.Introspection).Restriction.Should().Be(GraphQlSourceRestriction.Unclear);

        var off = Read(("A/A.csproj", "<Project />"), ("A/Program.cs", "app.MapGraphQL();\nservices.AddGraphQLServer().DisableIntrospection();"));
        off.Modules.Single().Setting(GraphQlSourceTool.Introspection).Restriction.Should().Be(GraphQlSourceRestriction.AlwaysOff);

        var none = Read(("A/A.csproj", "<Project />"), ("A/Program.cs", "app.MapControllers();"));
        none.Modules.Should().BeEmpty();
        none.Limitations.Should().Contain(l => l.Contains("No production project with MapGraphQL"));
    }

    [Fact]
    public void Store_keeps_the_import_before_of_the_same_archive_for_before_and_after()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gqx-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new GraphQlExposureSourceStore(dir);
            GraphQlExposureSourceStore.FamilyOf("M2LB (11).zip").Should().Be(GraphQlExposureSourceStore.FamilyOf("M2LB.zip"));
            store.Save("import:import-a", new GraphQlExposureSourceResult { ImportId = "import-a", ArchiveName = "M2LB.zip", CapturedAt = DateTimeOffset.UnixEpoch });
            store.Save("import:import-b", new GraphQlExposureSourceResult { ImportId = "import-b", ArchiveName = "M2LB (11).zip", CapturedAt = DateTimeOffset.UnixEpoch.AddDays(1) });
            store.Read("import:import-b").Select(r => r.ImportId).Should().Equal("import-b", "import-a");
            store.Read("import:import-a").Select(r => r.ImportId).Should().Equal("import-a");
            store.Read("import:unknown").Should().BeEmpty();
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    /// <summary>Opt-in: BIRKNEXT_M2LB_ZIP points at a real M2LB archive (read only, in memory).</summary>
    [Fact]
    public void Real_M2LB_archive_when_given()
    {
        var path = Environment.GetEnvironmentVariable("BIRKNEXT_M2LB_ZIP");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        using var zip = ZipFile.OpenRead(path);
        var files = zip.Entries.Where(e => e.FullName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(e => { using var r = new StreamReader(e.Open()); return (e.FullName, r.ReadToEnd()); }).ToList();
        var result = GraphQlExposureSourceCheck.Read("real", Path.GetFileName(path), files, DateTimeOffset.UtcNow);
        var lines = result.Modules.SelectMany(m => m.Settings.Select(s => $"{m.Module} {s.Tool}: {s.Restriction} {s.EnvironmentCheck} {s.File}:{s.Line} {s.SetAt}"));
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "gqx-real.txt"), [$"{result.Modules.Count} modules", .. lines]);
        result.Modules.Should().HaveCount(5);
        result.Modules.SelectMany(m => m.Settings.Where(s => s.Tool != GraphQlSourceTool.SchemaDownload)).Should().OnlyContain(s => s.Restriction == GraphQlSourceRestriction.RestrictedToLocal);
    }
}
