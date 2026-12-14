using System.IO.Compression;
using System.Text;

namespace BirkNext.JourneyData;

/// <summary>
/// 2026-12-14: a SYNTHETIC multi-module .NET source with the shapes a test lead found by hand in an M2LB story (no M2LB file is copied):
/// <list type="bullet">
/// <item>{Family}.Common at three exact versions inside one source: 6.6.0 in 4 projects, 6.3.0 in PersonService (2), 6.2.0 in MeldingsutvekslerReceiver (2);</item>
/// <item>a committed packages.lock.json (Api only) that resolves a vulnerable indirect package (<see cref="VulnerableTransitive"/> <see cref="VulnerableVersion"/>)
///   and a private indirect one ({Family}.Common.Logging); optional, for the honest «not checked» case;</item>
/// <item>an override reference: Microsoft.Bcl.Cryptography 11.0.1 in the Aspire AppHost, with a comment saying it raises what Aspire.Hosting.SqlServer brings in;</item>
/// <item>NoWarn NU1608 in a test project (Proxy integration, with WireMock.Net and Microsoft.CodeAnalysis.Common 5.12.0) and NU1903 in a production project
///   (PersonService.Api); TreatWarningsAsErrors on in the root Directory.Build.props;</item>
/// <item>a .vulnerable-packages-ignore with or without an entry for <see cref="AdvisoryId"/>, and a .trivyignore with comments only.</item>
/// </list>
/// Used by the backend unit tests (BirkNext.Api.Tests, linked) and the Playwright journey DependencyReviewGapsWorkflowTests, which builds the ZIP at
/// test time. Nothing is written to disk here; never write the ZIP into AIAssisted/testdata.
/// </summary>
public static class DependencyReviewGapsSource
{
    public const string VulnerableTransitive = "System.Text.Encodings.Web";
    public const string VulnerableVersion = "4.5.0";
    public const string FixedVersion = "4.5.1";
    public const string AdvisoryId = "GHSA-ghhp-997w-qr28";

    private static string Csproj(string body, string? properties = null) =>
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n" + (properties ?? "") + "  </PropertyGroup>\n\n  <ItemGroup>\n" + body + "  </ItemGroup>\n\n</Project>\n";

    private static string Ref(string id, string version) => $"    <PackageReference Include=\"{id}\" Version=\"{version}\" />\n";

    /// <summary>The source's files (path → content). <paramref name="family"/> names the own package family ({family}.Common).</summary>
    public static IReadOnlyList<(string Path, string Content)> Files(string family = "M2LB", bool lockFile = true, bool ignoreEntries = true)
    {
        var common = $"{family}.Common";
        var files = new List<(string, string)>
        {
            ("Directory.Build.props", "<Project>\n  <PropertyGroup>\n    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>\n  </PropertyGroup>\n</Project>\n"),
            (".vulnerable-packages-ignore",
                "# Accepted NuGet package vulnerabilities.\n#\n#   <GHSA id>  <package id>  <re-evaluate by, YYYY-MM-DD>  <why the risk is accepted>\n#\n# Example:\n# GHSA-xxxx-xxxx-xxxx  Some.Package  2027-01-15  Not reachable.\n"
                + (ignoreEntries ? $"{AdvisoryId}  {VulnerableTransitive}  2027-01-15  Not reachable: only the test host encodes untrusted text.\n" : "")),
            (".trivyignore", "# Accepted container-image vulnerabilities.\n# Example:\n# CVE-2026-12345\n"),
            ($"Api/src/{family}.Api/{family}.Api.csproj", Csproj(Ref(common, "6.6.0") + Ref("Serilog", "4.0.0"), "    <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>\n")),
            ($"Api/src/{family}.Api/Program.cs", $"using {common};\nusing Serilog;\n\nConsole.WriteLine(\"api\");\n"),
            ($"Api/tests/{family}.Api.Tests/{family}.Api.Tests.csproj", Csproj(Ref(common, "6.6.0") + Ref("Microsoft.NET.Test.Sdk", "18.0.0") + Ref("xunit.v3", "3.1.0"), "    <IsPackable>false</IsPackable>\n")),
            ("Aspire/Aspire.AppHost/Aspire.AppHost.csproj", Csproj(
                Ref("Aspire.Hosting.SqlServer", "13.0.0") + Ref(common, "6.6.0")
                + "    <!-- Raises the Microsoft.Bcl.Cryptography version Aspire.Hosting.SqlServer brings in (GHSA-jhxf-6qff-p2jg); remove when Aspire ships the fix. -->\n"
                + Ref("Microsoft.Bcl.Cryptography", "11.0.1"), "    <OutputType>Exe</OutputType>\n")),
            ($"PersonService/src/{family}.PersonService.Api/{family}.PersonService.Api.csproj", Csproj(Ref(common, "6.3.0"), "    <NoWarn>$(NoWarn);NU1903;CS1591</NoWarn>\n")),
            ($"PersonService/src/{family}.PersonService.Domain/{family}.PersonService.Domain.csproj", Csproj(Ref(common, "6.3.0"))),
            ($"MeldingsutvekslerReceiver/src/{family}.Mu.Core/{family}.Mu.Core.csproj", Csproj(Ref(common, "6.2.0"))),
            ($"MeldingsutvekslerReceiver/src/{family}.Mu.Host/{family}.Mu.Host.csproj", Csproj(Ref(common, "6.2.0"))),
            ($"Proxy/tests/{family}.Proxy.Integration/{family}.Proxy.Integration.csproj", Csproj(
                Ref(common, "6.6.0") + Ref("WireMock.Net", "1.6.0") + Ref("Microsoft.CodeAnalysis.Common", "5.12.0"),
                "    <IsPackable>false</IsPackable>\n    <NoWarn>$(NoWarn);NU1608</NoWarn>\n")),
        };
        if (lockFile)
            files.Add(($"Api/src/{family}.Api/packages.lock.json", $$"""
                {
                  "version": 1,
                  "dependencies": {
                    "net10.0": {
                      "{{common}}": { "type": "Direct", "requested": "[6.6.0, )", "resolved": "6.6.0", "contentHash": "a", "dependencies": { "{{common}}.Logging": "6.6.0", "{{VulnerableTransitive}}": "{{VulnerableVersion}}" } },
                      "Serilog": { "type": "Direct", "requested": "[4.0.0, )", "resolved": "4.0.0", "contentHash": "b" },
                      "{{common}}.Logging": { "type": "Transitive", "resolved": "6.6.0", "contentHash": "c" },
                      "{{VulnerableTransitive}}": { "type": "Transitive", "resolved": "{{VulnerableVersion}}", "contentHash": "d" }
                    }
                  }
                }
                """.Replace("\r\n", "\n")));
        return files;
    }

    /// <summary>The source as a ZIP (built in memory at test time).</summary>
    public static byte[] Zip(string family = "M2LB", bool lockFile = true, bool ignoreEntries = true)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, content) in Files(family, lockFile, ignoreEntries))
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        return stream.ToArray();
    }
}
