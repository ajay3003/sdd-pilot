using System.Text.Json.Nodes;
using BirkNext.E2E.Runtime;
using FluentAssertions;

namespace BirkNext.E2E.Runtime.Tests;

/// <summary>
/// Missing things 3.7: the one form XML writer shared by BirkNext's Skolenærvær pack and the integration testflyt (the contract test in
/// BirkNext.Api.Tests compares the two end to end; these pin the writer's own rules).
/// </summary>
public sealed class E2eAltinnFormXmlTests
{
    private const string Ns = "https://example.test/form";

    [Fact]
    public void Elements_follow_the_schema_order_not_the_model_order_and_nest_by_path()
    {
        var model = E2eAltinnFormXml.Model([("B", "2"), ("A.Y", "y"), ("A.X", "x"), ("Extra", "e")]);

        var xml = E2eAltinnFormXml.ToXml(model, ["A.X", "A.Y", "B"], "Root", Ns, qualified: true);

        xml.Should().Be($"<?xml version=\"1.0\" encoding=\"utf-8\"?><Root xmlns=\"{Ns}\"><A><X>x</X><Y>y</Y></A><B>2</B><Extra>e</Extra></Root>",
            "an XSD sequence is order-sensitive; a field the schema does not list goes last");
    }

    [Fact]
    public void Child_elements_are_unqualified_when_the_schema_says_so_and_numbers_keep_their_JSON_text()
    {
        var model = new JsonObject { ["Hours"] = 18.5, ["Name"] = "N" };

        var xml = E2eAltinnFormXml.ToXml(model, ["Name", "Hours"], "Root", Ns, qualified: false);

        xml.Should().Be($"<?xml version=\"1.0\" encoding=\"utf-8\"?><Root xmlns=\"{Ns}\"><Name xmlns=\"\">N</Name><Hours xmlns=\"\">18.5</Hours></Root>");
    }
}
