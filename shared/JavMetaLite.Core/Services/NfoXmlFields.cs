using System.Xml.Linq;

namespace JavMetaLite.Core.Services;

// Import and round-trip editing must agree on which XML belongs to the movie.
// A plugin can use the same local names in a different namespace.
internal static class NfoXmlFields
{
    private static readonly HashSet<string> StandardAttributeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "type", "default", "aspect", "preview", "max", "name", "order"
    };

    internal static bool IsExtensionAttribute(XAttribute attribute) => !attribute.IsNamespaceDeclaration &&
        (attribute.Name.Namespace != XNamespace.None || !StandardAttributeNames.Contains(attribute.Name.LocalName));

    internal static IEnumerable<XElement> Elements(XElement parent, string localName) =>
        parent.Elements(parent.Name.Namespace + localName);

    internal static string ChildValue(XElement parent, string localName) =>
        ScalarText(Elements(parent, localName).FirstOrDefault());

    internal static string ScalarText(XElement? field)
    {
        if (field is null) return string.Empty;
        // Preserve the historic handling of plain text and unqualified markup.
        // XElement.Value would concatenate private descendant text as well.
        return HasForeignChildren(field)
            ? string.Concat(field.Nodes().OfType<XText>().Select(text => text.Value)).Trim()
            : field.Value.Trim();
    }

    internal static void SetTextPreservingAttributes(XElement field, string value)
    {
        if (ScalarText(field) == value) return;
        var mixed = HasForeignChildren(field);
        var old = field.Nodes().Where(node => node is XText || !mixed && node is XElement).ToArray();
        if (value.Length != 0)
        {
            if (old.Length == 0) field.AddFirst(new XText(value));
            else old[0].AddBeforeSelf(new XText(value));
        }
        foreach (var node in old) node.Remove();
    }

    internal static void RemoveScalar(XElement field)
    {
        // An empty managed value may still be the only container for plugin data.
        if (HasForeignChildren(field) || field.Attributes().Any(IsExtensionAttribute) ||
            field.Nodes().Any(node => node is XComment or XProcessingInstruction))
            SetTextPreservingAttributes(field, string.Empty);
        else field.Remove();
    }

    private static bool HasForeignChildren(XElement field) =>
        field.HasElements && field.Descendants().Any(child => child.Name.Namespace != field.Name.Namespace);
}
