using System.Text.Json.Nodes;
using System.Xml.Linq;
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

    [Theory]
    [InlineData(XsdFixtures.V082)]
    [InlineData(XsdFixtures.V200)]
    [InlineData(XsdFixtures.V201)]
    public void The_Skolenaervaer_form_fits_each_real_XSD_version_it_is_written_for(string xsd)
    {
        // Missing things 3.12: the same field map and the same writer; the nesting, order, namespace and formats come from the version's model.
        var model = XsdFixtures.Model(xsd);
        var from = new DateOnly(2026, 12, 1);
        var to = new DateOnly(2026, 12, 14);
        string Path(string element) => E2eAltinnFormSchema.Find(model, element).Field!.Path;
        var start = E2eAltinnFormSchema.Find(model, "Periode.StartDato").Field!;
        var end = E2eAltinnFormSchema.Find(model, "Periode.SluttDato").Field!;
        var hours = E2eAltinnFormSchema.Find(model, "AntallTimerEtterPlanen").Field!;
        var actual = E2eAltinnFormSchema.Find(model, "AntallTimerFaktiskNaervaer").Field!;

        var xml = E2eAltinnFormXml.ToXml(model,
        [
            (Path("AntallTimerFaktiskNaervaer"), E2eAltinnFormSchema.NumberText("18", actual)!),
            (Path("Periode.SluttDato"), E2eAltinnFormSchema.DateText(to, end)!),
            (Path("Klient.Identifikator.Fodselsnummer"), "04061076692"),
            (Path("AntallTimerEtterPlanen"), E2eAltinnFormSchema.NumberText("20", hours)!),
            (Path("Periode.StartDato"), E2eAltinnFormSchema.DateText(from, start)!),
        ]);

        XsdFixtures.AssertFitsXsd(xml, xsd);
        var hoursElement = XDocument.Parse(xml).Descendants().Single(e => e.Name.LocalName == "AntallTimerEtterPlanen");
        hoursElement.Parent!.Name.LocalName.Should().Be(xsd == XsdFixtures.V201 ? "Skolenaervaer" : "SkolenaervaerRegistrering");
    }

    [Fact]
    public void Writing_the_v2_0_0_form_at_the_root_does_not_fit_its_XSD()
    {
        // The check above is not vacuous: the old flat layout against the v2.0.0 altinn XSD is caught.
        var model = XsdFixtures.Model(XsdFixtures.V200);
        var xml = E2eAltinnFormXml.ToXml(model, [("Klient.Identifikator.Fodselsnummer", "04061076692"), ("AntallTimerEtterPlanen", "20")]);

        var check = () => XsdFixtures.AssertFitsXsd(xml, XsdFixtures.V200);
        check.Should().Throw<Exception>().WithMessage("*AntallTimerEtterPlanen must be a child of Skolenaervaer*");
    }

    [Fact]
    public void Child_elements_are_unqualified_when_the_schema_says_so_and_numbers_keep_their_JSON_text()
    {
        var model = new JsonObject { ["Hours"] = 18.5, ["Name"] = "N" };

        var xml = E2eAltinnFormXml.ToXml(model, ["Name", "Hours"], "Root", Ns, qualified: false);

        xml.Should().Be($"<?xml version=\"1.0\" encoding=\"utf-8\"?><Root xmlns=\"{Ns}\"><Name xmlns=\"\">N</Name><Hours xmlns=\"\">18.5</Hours></Root>");
    }
}
