using BirkNext.TestData;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestData;

/// <summary>
/// 2026-12-10 (user: «BirkNext should calculate it automatically when the BirkId changes»; «such fields should have some kind of type»):
/// an M2LB barnRegistreringId is the first 16 bytes of SHA-256 over the BirkId, as M2LB's PersonAdapter makes it.
/// </summary>
public sealed class M2lbChildIdsTests
{
    [Theory]
    [InlineData("B022-0059", "04cc7cef-923b-39a9-c5cc-e9b681bef83a")]
    [InlineData("B022-0098", "2efb4448-d4d3-a56b-ad13-3770b2a9f2f5")]
    [InlineData(" B022-0059 ", "04cc7cef-923b-39a9-c5cc-e9b681bef83a")]
    public void The_id_is_calculated_from_the_BirkId_as_M2LB_does(string birkId, string expected) =>
        M2lbChildIds.BarnRegistreringId(birkId).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("22-0059")]
    [InlineData("B22-059")]
    public void Something_that_is_not_a_BirkId_gives_no_id(string? birkId)
    {
        M2lbChildIds.BarnRegistreringId(birkId).Should().BeNull();
        TestDataResourceRules.TypeError(TestDataPrimitive.BirkId, birkId ?? "x").Should().NotBeNull();
    }

    private static TestDataTypedEntry Birk(string v) => new("birkId", TestDataPrimitive.BirkId, v);
    private static TestDataTypedEntry Barn(string? v) => new("barnRegistreringId", TestDataPrimitive.BarnRegistreringId, v);

    [Fact]
    public void Saving_fills_an_empty_id_from_the_row_s_BirkId_and_keeps_a_typed_one()
    {
        var content = new TestDataResourceContent
        {
            Kind = TestDataResourceKind.Dataset,
            Rows =
            [
                new("a", [Birk("B022-0059"), Barn("")]),
                new("b", [Birk("B022-0098")]),                       // empty cell: the column exists in another row
                new("c", [Birk("B022-0098"), Barn("11111111-1111-4111-8111-111111111111")]),
            ],
        };
        var filled = M2lbChildIds.Fill(content);
        filled.Rows[0].Values.Single(v => v.Name == "barnRegistreringId").Value.Should().Be("04cc7cef-923b-39a9-c5cc-e9b681bef83a");
        filled.Rows[1].Values.Single(v => v.Name == "barnRegistreringId").Value.Should().Be("2efb4448-d4d3-a56b-ad13-3770b2a9f2f5");
        filled.Rows[2].Values.Single(v => v.Name == "barnRegistreringId").Value.Should().Be("11111111-1111-4111-8111-111111111111", "a typed id is kept");

        var record = M2lbChildIds.Fill(new TestDataResourceContent { Kind = TestDataResourceKind.KeyValue, Entries = [Birk("B022-0059"), Barn(null)] });
        record.Entries[1].Value.Should().Be("04cc7cef-923b-39a9-c5cc-e9b681bef83a");
        TestDataResourceRules.TypeError(TestDataPrimitive.BarnRegistreringId, record.Entries[1].Value).Should().BeNull();
    }

    [Fact]
    public void A_case_reading_an_empty_barnRegistreringId_gets_it_from_the_BirkId()
    {
        var content = new TestDataResourceContent { Kind = TestDataResourceKind.Dataset, Rows = [new("barn", [Birk("B022-0059")])] };
        var (changes, problem) = ApiCaseRunner.ResolveTestData("barnRegistreringId = {testdata:x/barn/barnRegistreringId}", a => a == "x" ? content : null);
        problem.Should().BeNull();
        changes.Should().Be("barnRegistreringId = 04cc7cef-923b-39a9-c5cc-e9b681bef83a");
    }
}
