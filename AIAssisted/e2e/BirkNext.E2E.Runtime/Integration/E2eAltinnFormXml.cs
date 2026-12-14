using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// 2026-12-14 (missing things 3.7): the one Altinn form XML writer. BirkNext's Skolenærvær pack (SkoleNaervaerAltinnExecutor.ToXml) and the
/// Headless E2E integration runner (and so the copy under <c>lib/BirkNext.E2E.Runtime</c> in M2lbE2eTests) both call this, so the form an
/// integration testflyt submits is written exactly as the pack writes it: the schema's root element in its namespace, child elements qualified
/// when the schema's ElementFormDefault is Qualified, and elements in schema order (an XSD sequence is order-sensitive).
/// 2026-12-14 (missing things 3.12): the writer holds no schema version. Root, namespace, qualification, nesting and order all come from the
/// data model it is given (<see cref="E2eFormModel"/>, read from the app or an XSD); callers place their fields with
/// <see cref="E2eAltinnFormSchema.Find"/>, so the hours land at the root in one version and under <c>SkolenaervaerRegistrering</c> in another.
/// </summary>
public static class E2eAltinnFormXml
{
    /// <summary>
    /// Writes the values at their model paths (from <see cref="E2eAltinnFormSchema.Find"/>) with the model's root element, namespace,
    /// qualification and order. The model must name a root element and a namespace.
    /// </summary>
    public static string ToXml(E2eFormModel schema, IEnumerable<(string Path, string Value)> values) =>
        ToXml(Model(values), schema.Fields.Select(field => field.Path).ToList(),
            schema.RootElement ?? throw new ArgumentException("The data model names no XML root element."),
            schema.Namespace ?? throw new ArgumentException("The data model names no XML namespace."), schema.Qualified);

    /// <summary>
    /// Writes <paramref name="model"/> as XML. <paramref name="schemaOrder"/> lists the schema's field paths (dotted, e.g.
    /// <c>Periode.StartDato</c>) in schema order; an element is placed by the first path that is it or lies under it, and an element the schema
    /// does not list goes last, in the model's order. String leaves are written as they are; numbers as their invariant JSON number text.
    /// </summary>
    public static string ToXml(JsonObject model, IReadOnlyList<string> schemaOrder, string rootElement, string ns, bool qualified)
    {
        XNamespace target = ns;
        var child = qualified ? target : XNamespace.None;
        var root = new XElement(target + rootElement);
        Add(root, model, "");
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root).Declaration + root.ToString(SaveOptions.DisableFormatting);

        int Order(string path)
        {
            for (var index = 0; index < schemaOrder.Count; index++)
                if (schemaOrder[index] == path || schemaOrder[index].StartsWith(path + ".", StringComparison.Ordinal)) return index;
            return int.MaxValue;
        }

        void Add(XElement parent, JsonObject node, string prefix)
        {
            foreach (var (name, value) in node.OrderBy(item => Order(prefix + item.Key)).ToArray())
            {
                var element = new XElement(child + name);
                if (value is JsonObject nested) Add(element, nested, $"{prefix}{name}.");
                else if (value is JsonValue leaf)
                    element.Value = leaf.TryGetValue<string>(out var text) ? text : leaf.ToJsonString();
                parent.Add(element);
            }
        }
    }

    /// <summary>The model for <see cref="ToXml"/> from dotted paths and their values, nested by path, in the order given.</summary>
    public static JsonObject Model(IEnumerable<(string Path, string Value)> fields)
    {
        var model = new JsonObject();
        foreach (var (path, value) in fields)
        {
            var node = model;
            var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
            foreach (var segment in segments[..^1])
            {
                if (node[segment] is not JsonObject next) { next = new JsonObject(); node[segment] = next; }
                node = next;
            }
            node[segments[^1]] = value;
        }
        return model;
    }
}
