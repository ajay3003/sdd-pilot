using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.TestData;
using BirkNext.TestData;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-10 (user: «I dont want any hardcoded testdata»; «Always use BirkIds I sent you instead of using synthetic one»): seeded testplans name
/// no child or user id — every id lives in Test Data, and an automated case reads it with {testdata:alias/row/field}. The only exception is a
/// quote from M2LB's own specification (a source's «then»), which must stay word for word.
/// </summary>
public sealed class NoHardcodedTestDataTests
{
    private static readonly Regex BirkId = new(@"\bB\d{3}-\d{2,4}\b");
    private static readonly Regex Uuid = new(@"\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b", RegexOptions.IgnoreCase);
    private static readonly Regex Reference = new(@"\{testdata:(?<alias>[^/{}]+)/(?<row>[^/{}]+)/(?<field>[^/{}]+)\}");

    private static string Folder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "BirkNext.Api", "Services", "TestPlanning", "PermanentPlans"));

    private static IEnumerable<(string Plan, string Path, string Text)> Strings(JsonElement e, string plan, string path)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                    if (p.Name != "then") // a quote from the source specification
                        foreach (var s in Strings(p.Value, plan, $"{path}/{p.Name}")) yield return s;
                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var item in e.EnumerateArray()) foreach (var s in Strings(item, plan, $"{path}[{i++}]")) yield return s;
                break;
            case JsonValueKind.String:
                yield return (plan, path, e.GetString()!);
                break;
        }
    }

    private static IEnumerable<(string Plan, string Path, string Text)> AllStrings() =>
        Directory.EnumerateFiles(Folder(), "*.json").SelectMany(f => Strings(JsonDocument.Parse(File.ReadAllText(f)).RootElement, Path.GetFileName(f), ""));

    [Fact]
    public void No_seeded_testplan_names_a_child_or_user_id()
    {
        var found = AllStrings().Where(s => BirkId.IsMatch(s.Text) || Uuid.IsMatch(s.Text)).Select(s => $"{s.Plan}{s.Path}: {s.Text}").ToList();
        found.Should().BeEmpty("ids belong in Test Data; a case refers to them");
    }

    [Fact]
    public void Every_Test_Data_reference_in_a_seeded_testplan_names_a_seeded_row_and_field()
    {
        var seeds = AuthoredTestDataSeeds.Load().SelectMany(s => s.Resources).ToDictionary(r => r.Alias, r => r.Content);
        var references = AllStrings().SelectMany(s => Reference.Matches(s.Text).Select(m => (s.Plan, m))).ToList();
        references.Should().NotBeEmpty();
        foreach (var (plan, m) in references)
        {
            var (alias, row, field) = (m.Groups["alias"].Value, m.Groups["row"].Value, m.Groups["field"].Value);
            seeds.Should().ContainKey(alias, $"{plan} refers to {m.Value}");
            var r = seeds[alias].Rows.SingleOrDefault(x => x.Id == row);
            r.Should().NotBeNull($"{plan} refers to {m.Value}");
            // A missing field is allowed only where the tester fills it in (case handler ids) or BirkNext calculates it (barnRegistreringId).
            if (r!.Values.All(v => v.Name != field))
                field.Should().BeOneOf(["brukerId", "barnRegistreringId"], $"{plan} refers to {m.Value}, which the seed does not have");
        }
    }

    [Fact]
    public void Seeded_children_are_the_tester_s_QA_children_and_their_ids_are_calculated()
    {
        var rows = AuthoredTestDataSeeds.Load().SelectMany(s => s.Resources).SelectMany(r => r.Content.Rows.Select(row => (r.Alias, Row: row)))
            .Where(x => x.Row.Values.Any(v => v.Name == "birkId")).ToList();
        rows.Should().NotBeEmpty();
        foreach (var (alias, row) in rows)
        {
            var birkId = row.Values.Single(v => v.Name == "birkId");
            birkId.Type.Should().Be(TestDataPrimitive.BirkId, $"{alias}/{row.Id}");
            birkId.Value.Should().NotStartWith("B999", $"{alias}/{row.Id}: no made-up series");
            if (row.Values.SingleOrDefault(v => v.Name == "barnRegistreringId") is { } id)
            {
                id.Type.Should().Be(TestDataPrimitive.BarnRegistreringId, $"{alias}/{row.Id}");
                id.Value.Should().Be(M2lbChildIds.BarnRegistreringId(birkId.Value), $"{alias}/{row.Id}: calculated as M2LB does");
            }
        }
        rows.Where(x => x.Alias is "kode67-barn" or "us51990-barn" or "us52881-barn")
            .Select(x => x.Row.Values.Single(v => v.Name == "birkId").Value).Distinct().Should().BeEquivalentTo(["B022-0059", "B022-0098"]);
    }

    /// <summary>2026-12-10 (user: «yes seed the local set»): a local M2LB reads «kode67-saksbehandlere-lokal» (M2LB's dev users); DEV/QA never do.</summary>
    [Fact]
    public void A_local_application_reads_the_local_variant_and_every_other_environment_the_item_itself()
    {
        TestDataVariants.IsLocal("Local", "https://localhost:7001").Should().BeTrue();
        TestDataVariants.IsLocal("Development", "http://127.0.0.1:5000").Should().BeTrue();
        TestDataVariants.IsLocal("QA", "https://localhost:7001").Should().BeFalse("only a Local or Development environment");
        TestDataVariants.IsLocal("Development", "https://m2lb.dev.example.no").Should().BeFalse("only an address on this computer");

        var seeds = AuthoredTestDataSeeds.Load().SelectMany(s => s.Resources).ToDictionary(r => r.Alias, r => r.Content);
        TestDataResourceContent? Find(string a) => seeds.GetValueOrDefault(a);
        var local = ApiCaseRunner.ResolveTestData("{testdata:kode67-saksbehandlere/saksbehandler-a/brukerId}", a => TestDataVariants.Find(a, true, Find));
        local.Changes.Should().Be("11111111-1111-1111-1111-111111111111", "M2LB's own dev user, whose id is its token in a local M2LB");
        var qa = ApiCaseRunner.ResolveTestData("{testdata:kode67-saksbehandlere/saksbehandler-a/brukerId}", a => TestDataVariants.Find(a, false, Find));
        qa.Problem.Should().NotBeNull("in DEV and QA the tester fills in the environment's own users");
        ApiCaseRunner.ResolveTestData("{testdata:kode67-barn/kode6/birkId}", a => TestDataVariants.Find(a, true, Find)).Changes.Should().Be("B022-0098", "no local variant: the item itself");
    }

    [Fact]
    public void Expected_answers_and_variables_read_Test_Data_too()
    {
        var content = new TestDataResourceContent
        {
            Kind = TestDataResourceKind.Dataset,
            Rows = [new("kode6", [new("birkId", TestDataPrimitive.BirkId, "B022-0098")])],
        };
        var (expect, problem) = ApiCaseRunner.ResolveTestData("inneholder ikke: {testdata:k/kode6/birkId}", a => a == "k" ? content : null);
        problem.Should().BeNull();
        expect.Should().Be("inneholder ikke: B022-0098");
        ApiCaseRunner.ResolveTestData("""{"id":"{testdata:k/kode6/barnRegistreringId}"}""", a => a == "k" ? content : null).Changes
            .Should().Be($$"""{"id":"{{M2lbChildIds.BarnRegistreringId("B022-0098")}}"}""");
    }
}
