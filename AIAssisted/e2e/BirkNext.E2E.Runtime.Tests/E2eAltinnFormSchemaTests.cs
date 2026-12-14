using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using BirkNext.E2E.Runtime;
using FluentAssertions;

namespace BirkNext.E2E.Runtime.Tests;

/// <summary>The real Skolenærvær form schemas linked from AIAssisted/xsd (byte for byte), and an Altinn-style JSON schema made from one.</summary>
internal static class XsdFixtures
{
    public const string V082 = "bufdir_barnevern_tiltak_skolenaervaer_v0_8_2_altinn.xsd";
    public const string V200 = "bufdir_barnevern_tiltak_skolenaervaer_v2_0_0_altinn.xsd";
    public const string V201 = "bufdir.barnevern.tiltak.skolenaervaer.v2.0.1.flat.xsd";

    /// <summary>The Skolenærvær field map's elements (the same names as BirkNext.E2E.Generator.SkolenaervaerFormMap).</summary>
    public static readonly string[] FieldMap = ["Klient.Identifikator.Fodselsnummer", "Periode.StartDato", "Periode.SluttDato", "AntallTimerEtterPlanen", "AntallTimerFaktiskNaervaer"];

    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Xsd", name));

    public static E2eFormModel Model(string name) => E2eAltinnFormSchema.FromXsd(Read(name));

    /// <summary>
    /// The model as the Altinn app's <c>api/jsonschema/{dataType}</c> would publish it (nested properties, @xsdRootElement, @xsdNamespaces,
    /// ElementFormDefault), double-encoded as the endpoint does. Repeated elements are left out (the form writes none). <paramref name="without"/>
    /// drops elements, as a schema version that renamed or removed them would.
    /// </summary>
    public static string SchemaJson(E2eFormModel model, params string[] without)
    {
        var root = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
        foreach (var field in model.Fields.Where(f => !f.Path.Contains("[]", StringComparison.Ordinal) && !without.Any(w => f.Path == w || f.Path.EndsWith("." + w, StringComparison.Ordinal))))
        {
            var node = root;
            var segments = field.Path.Split('.');
            foreach (var segment in segments[..^1])
            {
                var properties = (JsonObject)node["properties"]!;
                node = properties[segment] as JsonObject ?? (JsonObject)(properties[segment] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() });
            }
            var leaf = field.Type == "object" ? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() }
                : field.Type == "integer" ? new JsonObject { ["type"] = "number", ["@xsdType"] = "nonNegativeInteger" }
                : new JsonObject { ["type"] = field.Type };
            if (field.Format is { } format) leaf["format"] = format;
            var own = (JsonObject)node["properties"]!;
            if (own[segments[^1]] is null) own[segments[^1]] = leaf;
        }
        root["@xsdRootElement"] = model.RootElement;
        root["@xsdNamespaces"] = new JsonObject { [""] = model.Namespace };
        root["@xsdSchemaAttributes"] = new JsonObject { ["ElementFormDefault"] = model.Qualified ? "Qualified" : "Unqualified" };
        return JsonValue.Create(root.ToJsonString())!.ToJsonString();
    }

    /// <summary>
    /// Checks a written form against the real XSD with <see cref="XmlSchemaSet"/>: the root is the schema's global element in its namespace, and
    /// every written element is a child the schema's content model allows at that place, in sequence order, with text its XSD simple type parses.
    /// The form is partial on purpose (the app fills Meldingshode itself), so whole-document validation would only report what BirkNext does not write.
    /// </summary>
    public static void AssertFitsXsd(string xml, string xsdName)
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader(Read(xsdName)), new XmlReaderSettings { XmlResolver = null })) set.Add(null, reader);
        set.Compile();
        var document = XDocument.Parse(xml);
        var root = document.Root!;
        var global = set.GlobalElements.Values.Cast<XmlSchemaElement>().Single(e => e.QualifiedName.Name == root.Name.LocalName);
        root.Name.NamespaceName.Should().Be(global.QualifiedName.Namespace, "the root is in the schema's namespace");
        Check(root, global);

        void Check(XElement written, XmlSchemaElement declared)
        {
            if (!written.HasElements)
            {
                var datatype = declared.ElementSchemaType!.Datatype!;
                var parse = () => datatype.ParseValue(written.Value, new NameTable(), null);
                parse.Should().NotThrow($"«{written.Value}» in {written.Name.LocalName} must be a valid {datatype.TypeCode}");
                return;
            }
            var children = Children(((XmlSchemaComplexType)declared.ElementSchemaType!).ContentTypeParticle).ToList();
            var last = -1;
            foreach (var child in written.Elements())
            {
                var index = children.FindIndex(c => c.QualifiedName.Name == child.Name.LocalName);
                index.Should().BeGreaterThanOrEqualTo(0, $"{child.Name.LocalName} must be a child of {written.Name.LocalName} in {xsdName}");
                index.Should().BeGreaterThan(last, $"{child.Name.LocalName} must follow the sequence order of {written.Name.LocalName}");
                child.Name.NamespaceName.Should().Be(set.Schemas().Cast<XmlSchema>().Single().ElementFormDefault == XmlSchemaForm.Qualified ? global.QualifiedName.Namespace : "");
                last = index;
                Check(child, children[index]);
            }
        }

        static IEnumerable<XmlSchemaElement> Children(XmlSchemaParticle? particle) => particle switch
        {
            XmlSchemaElement element => [element],
            XmlSchemaGroupBase group => group.Items.OfType<XmlSchemaParticle>().SelectMany(Children),
            _ => [],
        };
    }
}

/// <summary>
/// Missing things 3.12: the data model and the field lookup. The same code places the Skolenærvær field map in three real schema versions; no
/// version is «the truth» — each is just a model, and the writer follows whichever it is given.
/// </summary>
public sealed class E2eAltinnFormSchemaTests
{
    public static TheoryData<string, string, string, string, string> Versions() => new()
    {
        // xsd, where the hours sit, start-date format, hours type, namespace
        { XsdFixtures.V082, "SkolenaervaerRegistrering.AntallTimerEtterPlanen", "date-time", "number", "https://bufdir.no/barnevern.tiltak.skolenaervaer.v0.8.2.altinn" },
        { XsdFixtures.V200, "SkolenaervaerRegistrering.AntallTimerEtterPlanen", "date-time", "number", "https://bufdir.no/barnevern.tiltak.skolenaervaer.v2.0.0.altinn" },
        { XsdFixtures.V201, "AntallTimerEtterPlanen", "date", "integer", "https://bufdir.no/barnevern.tiltak.skolenaervaer.v2.0.1.flat" },
    };

    [Theory]
    [MemberData(nameof(Versions))]
    public void The_field_map_is_placed_by_the_schema_in_every_version(string xsd, string hoursPath, string dateFormat, string hoursType, string ns)
    {
        var model = XsdFixtures.Model(xsd);

        model.RootElement.Should().Be("Skolenaervaer");
        model.Namespace.Should().Be(ns);
        model.Version.Should().Be(ns);
        model.Qualified.Should().BeTrue();
        foreach (var element in XsdFixtures.FieldMap) E2eAltinnFormSchema.Find(model, element).Match.Should().Be(E2eFormElementMatch.Found, $"{element} in {xsd}");
        var hours = E2eAltinnFormSchema.Find(model, "AntallTimerEtterPlanen").Field!;
        hours.Path.Should().Be(hoursPath);
        hours.Type.Should().Be(hoursType);
        E2eAltinnFormSchema.Find(model, "Periode.StartDato").Field!.Format.Should().Be(dateFormat);
        E2eAltinnFormSchema.Find(model, "Klient.Identifikator.Fodselsnummer").Field!.Path.Should().Be("Klient.Identifikator.Fodselsnummer");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void The_JSON_schema_the_app_publishes_gives_the_same_model_as_the_XSD(string xsd, string hoursPath, string dateFormat, string hoursType, string ns)
    {
        var fromXsd = XsdFixtures.Model(xsd);
        var fromJson = E2eAltinnFormSchema.FromJsonSchema(XsdFixtures.SchemaJson(fromXsd), "skjema");

        fromJson.RootElement.Should().Be(fromXsd.RootElement);
        fromJson.Namespace.Should().Be(ns);
        fromJson.Qualified.Should().BeTrue();
        fromJson.DataType.Should().Be("skjema");
        var hours = E2eAltinnFormSchema.Find(fromJson, "AntallTimerEtterPlanen").Field!;
        (hours.Path, hours.Type).Should().Be((hoursPath, hoursType));
        E2eAltinnFormSchema.Find(fromJson, "Periode.SluttDato").Field!.Format.Should().Be(dateFormat);
    }

    [Fact]
    public void A_missing_element_is_Missing_and_a_bare_name_that_occurs_twice_is_Ambiguous()
    {
        var model = XsdFixtures.Model(XsdFixtures.V200);
        var renamed = E2eAltinnFormSchema.FromJsonSchema(XsdFixtures.SchemaJson(model, "AntallTimerEtterPlanen"));

        E2eAltinnFormSchema.Find(renamed, "AntallTimerEtterPlanen").Match.Should().Be(E2eFormElementMatch.Missing);
        E2eAltinnFormSchema.Find(model, "AntallTimerFravaer").Match.Should().Be(E2eFormElementMatch.Missing);
        var bare = E2eAltinnFormSchema.Find(model, "Fodselsnummer");
        bare.Match.Should().Be(E2eFormElementMatch.Ambiguous, "the sender's person in Meldingshode has one too");
        bare.Candidates.Should().Contain("Klient.Identifikator.Fodselsnummer");
    }

    [Theory]
    [InlineData("20", "number", "20")]
    [InlineData("18.5", "number", "18.5")]
    [InlineData("20", "integer", "20")]
    [InlineData("18.5", "integer", null)]
    [InlineData("tjue", "number", null)]
    public void Numbers_follow_the_models_type(string value, string type, string? expected) =>
        E2eAltinnFormSchema.NumberText(value, new E2eFormModelField("A", type, null, true)).Should().Be(expected);

    [Fact]
    public void The_form_data_type_is_the_one_data_type_with_app_logic()
    {
        E2eAltinnFormSchema.FormDataType("""{"dataTypes":[{"id":"ref-data-as-pdf"},{"id":"skjema_v9","appLogic":{"classRef":"App.Models.Skjema"}}]}""")
            .Should().Be(("skjema_v9", (string?)null));
        E2eAltinnFormSchema.FormDataType("""{"dataTypes":[{"id":"ref-data-as-pdf"}]}""").DataType.Should().BeNull();
        E2eAltinnFormSchema.FormDataType("""{"dataTypes":[{"id":"a","appLogic":{"classRef":"A"}},{"id":"b","appLogic":{"classRef":"B"}}]}""").Problem.Should().Contain("a, b");
    }
}
