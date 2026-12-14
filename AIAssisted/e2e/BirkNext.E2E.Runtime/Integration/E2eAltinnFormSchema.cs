using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Schema;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// One element of a form's data model: its dotted path from the root element (a repeated element ends in <c>[]</c>), its JSON type
/// (<c>string</c>, <c>number</c>, <c>integer</c>, <c>boolean</c> or <c>object</c>), its format (<c>date</c>, <c>date-time</c>) and whether it is required.
/// </summary>
public sealed record E2eFormModelField(string Path, string Type, string? Format, bool Required);

/// <summary>
/// A form's data model as the writer needs it: the fields in schema order, the XML root element and namespace, whether child elements are
/// qualified, and the data type it was read for. A new schema version is just another model: nothing in BirkNext names a version.
/// </summary>
public sealed record E2eFormModel(IReadOnlyList<E2eFormModelField> Fields, string? RootElement, string? Namespace, bool Qualified, string? DataType = null)
{
    /// <summary>The version the model names: its namespace (the Bufdir schemas carry the version there), else its data type.</summary>
    public string Version => Namespace ?? DataType ?? "ukjent versjon";
}

/// <summary>How an element of the field map was found in a data model.</summary>
public enum E2eFormElementMatch { Found, Missing, Ambiguous }

/// <summary>Where an element of the field map sits in a data model: the field, or why it could not be placed (the candidates when ambiguous).</summary>
public sealed record E2eFormElementPlacement(string Element, E2eFormElementMatch Match, E2eFormModelField? Field, IReadOnlyList<string> Candidates)
{
    public bool Found => Match == E2eFormElementMatch.Found;
}

/// <summary>
/// 2026-12-14 (missing things 3.12): the form's data model, read from the app (its application metadata and the form data type's JSON schema)
/// or from an XSD, and the lookup that places each field of a field map in it. A field map names elements, not versions: an entry is the
/// element's name with as many parent names as make it unique (<c>AntallTimerEtterPlanen</c>, <c>Periode.StartDato</c>,
/// <c>Klient.Identifikator.Fodselsnummer</c>), and where it sits — at the root or under <c>SkolenaervaerRegistrering</c> — comes from the
/// model. BirkNext's Skolenærvær pack and the integration testflyt both place their fields with <see cref="Find"/>, so a new schema version
/// needs no change; only a renamed or removed element does, and then the lookup names it.
/// </summary>
public static class E2eAltinnFormSchema
{
    private static readonly HashSet<string> IntegerXsdTypes = new(StringComparer.Ordinal)
    {
        "integer", "int", "long", "short", "byte", "nonNegativeInteger", "positiveInteger", "nonPositiveInteger", "negativeInteger",
        "unsignedInt", "unsignedLong", "unsignedShort", "unsignedByte",
    };

    /// <summary>
    /// Places one element of a field map: the leaf whose path is the element, else the one leaf whose path ends with it. None → Missing;
    /// several → Ambiguous (the entry needs another parent name). Objects are never a place for a value.
    /// </summary>
    public static E2eFormElementPlacement Find(E2eFormModel model, string element)
    {
        var leaves = model.Fields.Where(field => field.Type != "object").ToArray();
        var exact = leaves.Where(field => string.Equals(field.Path, element, StringComparison.Ordinal)).ToArray();
        var matches = exact.Length > 0 ? exact : leaves.Where(field => field.Path.EndsWith("." + element, StringComparison.Ordinal)).ToArray();
        return matches.Length switch
        {
            1 => new(element, E2eFormElementMatch.Found, matches[0], [matches[0].Path]),
            0 => new(element, E2eFormElementMatch.Missing, null, []),
            _ => new(element, E2eFormElementMatch.Ambiguous, null, [.. matches.Select(field => field.Path)]),
        };
    }

    /// <summary>The date as the field's format asks (<c>date</c> → 2026-12-01, <c>date-time</c> → 2026-12-01T00:00:00); null when the model gives neither.</summary>
    public static string? DateText(DateOnly date, E2eFormModelField field) => field.Format switch
    {
        "date" => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        "date-time" => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00",
        _ => null,
    };

    /// <summary>
    /// A number for a number or integer field, as invariant text; null when <paramref name="value"/> is no number, or not a whole number for an
    /// integer field (an XSD integer type such as <c>nonNegativeInteger</c>).
    /// </summary>
    public static string? NumberText(string value, E2eFormModelField field)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || double.IsNaN(number) || double.IsInfinity(number)) return null;
        if (field.Type == "integer") return number == Math.Floor(number) ? ((long)number).ToString(CultureInfo.InvariantCulture) : null;
        return number.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The form data type of an app's application metadata (<c>api/v1/applicationmetadata</c>): the one data type with app logic (a classRef).
    /// None or several → a problem, never a guess.
    /// </summary>
    public static (string? DataType, string? Problem) FormDataType(string applicationMetadataJson)
    {
        using var document = JsonDocument.Parse(applicationMetadataJson, new JsonDocumentOptions { MaxDepth = 64 });
        var candidates = new List<string>();
        if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("dataTypes", out var dataTypes) && dataTypes.ValueKind == JsonValueKind.Array)
            foreach (var item in dataTypes.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("appLogic", out var logic) || logic.ValueKind != JsonValueKind.Object) continue;
                var classRef = logic.TryGetProperty("classRef", out var cls) && cls.ValueKind == JsonValueKind.String ? cls.GetString() : null;
                if (string.IsNullOrWhiteSpace(classRef) || !item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 } dataType) continue;
                candidates.Add(dataType);
            }
        return candidates.Count switch
        {
            1 => (candidates[0], null),
            0 => (null, "appen har ingen skjemadatatype (ingen datatype med applogikk)"),
            _ => (null, $"appen har flere skjemadatatyper ({string.Join(", ", candidates)})"),
        };
    }

    /// <summary>
    /// An Altinn JSON schema (<c>api/jsonschema/{dataType}</c>) as a data model: leaf and object fields with dot paths in schema order. Handles
    /// what Altinn apps publish: a document that is itself a JSON string (the endpoint double-encodes it), local $ref, single oneOf/allOf,
    /// multi-part allOf (an XSD extension: base type first) and integer XSD types carried as "number" with an @xsdType. Reads @xsdRootElement,
    /// @xsdNamespaces and ElementFormDefault.
    /// </summary>
    public static E2eFormModel FromJsonSchema(string json, string? dataType = null)
    {
        using var outer = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 128 });
        using var inner = outer.RootElement.ValueKind == JsonValueKind.String ? JsonDocument.Parse(outer.RootElement.GetString() ?? "{}", new JsonDocumentOptions { MaxDepth = 128 }) : null;
        var root = (inner ?? outer).RootElement.Clone();
        var fields = new List<E2eFormModelField>();
        Walk(root, "", true, 0);
        var rootElement = root.TryGetProperty("@xsdRootElement", out var element) ? element.GetString() : null;
        var ns = root.TryGetProperty("@xsdNamespaces", out var namespaces) && namespaces.ValueKind == JsonValueKind.Object && namespaces.TryGetProperty("", out var defaultNs) ? defaultNs.GetString() : null;
        if (ns is null && root.TryGetProperty("@xsdSchemaAttributes", out var attrs) && attrs.TryGetProperty("TargetNamespace", out var target)) ns = target.GetString();
        var qualified = root.TryGetProperty("@xsdSchemaAttributes", out var schemaAttributes) && schemaAttributes.TryGetProperty("ElementFormDefault", out var form)
            && string.Equals(form.GetString(), "Qualified", StringComparison.OrdinalIgnoreCase);
        return new E2eFormModel(fields, rootElement, ns, qualified, dataType);

        void Walk(JsonElement node, string path, bool required, int depth)
        {
            if (depth > 16 || fields.Count > 5000) return;
            node = Resolve(root, node);
            if (Collect(node, 0) is { } shape)
            {
                if (path.Length > 0) fields.Add(new E2eFormModelField(path, "object", null, required));
                foreach (var (name, value) in shape.Properties)
                    Walk(value, path.Length == 0 ? name : $"{path}.{name}", required && shape.Required.Contains(name), depth + 1);
                return;
            }
            var type = Type(node);
            if (type == "array" && node.TryGetProperty("items", out var items)) { Walk(items, path + "[]", false, depth + 1); return; }
            if (path.Length > 0) fields.Add(new E2eFormModelField(path, type, node.TryGetProperty("format", out var format) ? format.GetString() : null, required));
        }

        // Properties of an object node, including every allOf part in order (an XSD extension puts the base type first).
        (List<(string Name, JsonElement Value)> Properties, HashSet<string> Required)? Collect(JsonElement node, int depth)
        {
            if (depth > 16) return null;
            var properties = new List<(string, JsonElement)>();
            var required = new HashSet<string>(StringComparer.Ordinal);
            var found = false;
            if (node.TryGetProperty("allOf", out var all) && all.ValueKind == JsonValueKind.Array)
                foreach (var part in all.EnumerateArray())
                    if (Collect(Resolve(root, part), depth + 1) is { } inherited)
                    {
                        found = true;
                        properties.AddRange(inherited.Properties.Where(item => properties.All(existing => existing.Item1 != item.Name)));
                        required.UnionWith(inherited.Required);
                    }
            if (node.TryGetProperty("properties", out var own) && own.ValueKind == JsonValueKind.Object)
            {
                found = true;
                foreach (var property in own.EnumerateObject())
                    if (!property.Name.StartsWith('@') && properties.All(existing => existing.Item1 != property.Name)) properties.Add((property.Name, property.Value));
            }
            if (node.TryGetProperty("required", out var req) && req.ValueKind == JsonValueKind.Array)
                required.UnionWith(req.EnumerateArray().Select(item => item.GetString() ?? ""));
            return found ? (properties, required) : null;
        }

        static JsonElement Resolve(JsonElement root, JsonElement node)
        {
            for (var guard = 0; guard < 16; guard++)
            {
                if (node.TryGetProperty("$ref", out var reference) && reference.GetString() is { } pointer && pointer.StartsWith("#/", StringComparison.Ordinal))
                {
                    var target = root;
                    foreach (var segment in pointer[2..].Split('/'))
                        if (!target.TryGetProperty(segment.Replace("~1", "/").Replace("~0", "~"), out target)) return node;
                    node = target;
                    continue;
                }
                if (!node.TryGetProperty("properties", out _))
                {
                    if (node.TryGetProperty("oneOf", out var one) && one.ValueKind == JsonValueKind.Array && one.GetArrayLength() == 1) { node = one[0]; continue; }
                    if (node.TryGetProperty("allOf", out var all) && all.ValueKind == JsonValueKind.Array && all.GetArrayLength() == 1) { node = all[0]; continue; }
                }
                return node;
            }
            return node;
        }

        static string Type(JsonElement node)
        {
            if (node.TryGetProperty("@xsdType", out var xsd) && xsd.GetString() is { } xsdType && IntegerXsdTypes.Contains(xsdType)) return "integer";
            return node.TryGetProperty("type", out var type)
                ? type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(item => item.GetString()).FirstOrDefault(item => item != "null") ?? "unknown" : type.GetString() ?? "unknown"
                : "unknown";
        }
    }

    /// <summary>
    /// A self-contained XSD (no include or import) as a data model, the same shape <see cref="FromJsonSchema"/> gives: the global element
    /// <paramref name="rootElement"/> (or the only one), its fields in sequence order (an extension's base first), xs:date → <c>date</c>,
    /// xs:dateTime → <c>date-time</c>, XSD integer types → <c>integer</c>, xs:double/decimal/float → <c>number</c>.
    /// </summary>
    public static E2eFormModel FromXsd(string xsd, string? rootElement = null)
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader(xsd), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            set.Add(null, reader);
        set.Compile();
        var schema = set.Schemas().Cast<XmlSchema>().Single();
        var globals = set.GlobalElements.Values.Cast<XmlSchemaElement>().ToArray();
        var root = rootElement is null
            ? globals.Length == 1 ? globals[0] : throw new ArgumentException($"The XSD has {globals.Length} global elements; name the root element.")
            : globals.SingleOrDefault(item => item.QualifiedName.Name == rootElement) ?? throw new ArgumentException($"The XSD has no global element {rootElement}.");
        var fields = new List<E2eFormModelField>();
        if (root.ElementSchemaType is XmlSchemaComplexType complex) Particle(complex.ContentTypeParticle, "", true, 0);
        return new E2eFormModel(fields, root.QualifiedName.Name, schema.TargetNamespace, schema.ElementFormDefault == XmlSchemaForm.Qualified);

        void Particle(XmlSchemaParticle? particle, string prefix, bool required, int depth)
        {
            if (particle is null || depth > 32) return;
            switch (particle)
            {
                case XmlSchemaElement element:
                    var repeated = element.MaxOccurs > 1;
                    var path = prefix + element.QualifiedName.Name + (repeated ? "[]" : "");
                    var isRequired = required && element.MinOccurs > 0 && !repeated;
                    if (element.ElementSchemaType is XmlSchemaComplexType { ContentTypeParticle: { } content } type && type.ContentType != XmlSchemaContentType.TextOnly)
                    {
                        fields.Add(new E2eFormModelField(path, "object", null, isRequired));
                        Particle(content, path + ".", isRequired, depth + 1);
                    }
                    else
                    {
                        var (jsonType, format) = Simple(element.ElementSchemaType?.Datatype?.TypeCode ?? XmlTypeCode.String);
                        fields.Add(new E2eFormModelField(path, jsonType, format, isRequired));
                    }
                    break;
                case XmlSchemaSequence sequence:
                    foreach (var item in sequence.Items.OfType<XmlSchemaParticle>()) Particle(item, prefix, required && sequence.MinOccurs > 0, depth + 1);
                    break;
                case XmlSchemaChoice choice:
                    foreach (var item in choice.Items.OfType<XmlSchemaParticle>()) Particle(item, prefix, false, depth + 1);
                    break;
                case XmlSchemaAll all:
                    foreach (var item in all.Items.OfType<XmlSchemaParticle>()) Particle(item, prefix, required, depth + 1);
                    break;
            }
        }

        static (string Type, string? Format) Simple(XmlTypeCode code) => code switch
        {
            XmlTypeCode.Date => ("string", "date"),
            XmlTypeCode.DateTime => ("string", "date-time"),
            XmlTypeCode.Integer or XmlTypeCode.Int or XmlTypeCode.Long or XmlTypeCode.Short or XmlTypeCode.Byte or XmlTypeCode.NonNegativeInteger
                or XmlTypeCode.PositiveInteger or XmlTypeCode.NonPositiveInteger or XmlTypeCode.NegativeInteger or XmlTypeCode.UnsignedInt
                or XmlTypeCode.UnsignedLong or XmlTypeCode.UnsignedShort or XmlTypeCode.UnsignedByte => ("integer", null),
            XmlTypeCode.Double or XmlTypeCode.Decimal or XmlTypeCode.Float => ("number", null),
            XmlTypeCode.Boolean => ("boolean", null),
            _ => ("string", null),
        };
    }
}
