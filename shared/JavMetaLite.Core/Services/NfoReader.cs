using System.Xml;
using System.Xml.Linq;
using System.Security.Cryptography;
using JavMetaLite.Core.Models;
using static JavMetaLite.Core.Services.NfoXmlFields;

namespace JavMetaLite.Core.Services;

public static class NfoReader
{
    public const long MaximumNfoBytes = 4 * 1024 * 1024;

    private static readonly HashSet<string> StandardElementNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "movie", "title", "originaltitle", "sorttitle", "customrating", "mpaa", "certification",
        "id", "uniqueid", "criticrating", "country", "premiered", "releasedate", "year",
        "runtime", "studio", "tagline", "plot", "outline", "rating", "ratings", "value", "votes",
        "userrating", "top250", "director", "credits", "actor", "name", "role", "type", "order",
        "thumb", "trailer", "genre", "tag", "set", "art", "fanart", "dateadded", "fileinfo",
        "streamdetails", "video", "audio", "subtitle", "codec", "aspect", "width", "height",
        "durationinseconds", "language", "channels", "scantype", "resume", "position", "total",
        "playcount", "lastplayed", "watched", "status", "code", "website", "lockedfields"
    };

    public static async Task<LocalMetadataBundle> ReadAsync(
        LocalSidecarPaths sidecars,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sidecars);
        if (string.IsNullOrWhiteSpace(sidecars.NfoPath))
        {
            throw new FileNotFoundException("影片旁没有找到同名 NFO。", sidecars.NfoPath);
        }

        FileSystemPathSemantics.ValidateUnambiguousPath(sidecars.NfoPath);
        var nfoPath = FileSystemPathSemantics.CanonicalizePath(sidecars.NfoPath);
        var fileInfo = new FileInfo(nfoPath);
        if (!fileInfo.Exists)
        {
            throw new FileNotFoundException("NFO 文件不存在。", nfoPath);
        }

        if (fileInfo.Length > MaximumNfoBytes)
        {
            throw new InvalidDataException($"NFO 文件过大，最大允许 {MaximumNfoBytes} 字节。");
        }

        byte[] nfoBytes;
        try
        {
            nfoBytes = await File.ReadAllBytesAsync(nfoPath, cancellationToken);
        }
        catch (IOException)
        {
            throw;
        }
        if (nfoBytes.LongLength > MaximumNfoBytes)
        {
            throw new InvalidDataException($"NFO 文件过大，最大允许 {MaximumNfoBytes} 字节。");
        }

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = false,
                IgnoreWhitespace = false,
                MaxCharactersInDocument = MaximumNfoBytes
            };
            await using var stream = new MemoryStream(nfoBytes, writable: false);
            using var reader = XmlReader.Create(stream, settings);
            document = await XDocument.LoadAsync(
                reader,
                LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo,
                cancellationToken);
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"无法安全读取 NFO：{exception.Message}", exception);
        }

        var root = document.Root;
        if (root is null || !string.Equals(root.Name.LocalName, "movie", StringComparison.Ordinal))
        {
            throw new InvalidDataException("NFO 根元素必须是 <movie>。");
        }

        var actors = Elements(root, "actor")
            .Select(element => new ActorMetadata(
                ChildValue(element, "name"),
                ChildValue(element, "thumb")))
            .Where(actor => !string.IsNullOrWhiteSpace(actor.Name))
            .GroupBy(actor => actor.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        var uniqueId = Elements(root, "uniqueid")
            .FirstOrDefault(element => string.Equals(
                element.Attribute("default")?.Value,
                "true",
                StringComparison.OrdinalIgnoreCase))
            ?? Elements(root, "uniqueid").FirstOrDefault();
        var tags = Elements(root, "tag")
            .Select(element => ScalarText(element))
            .Where(value => value.Length > 0)
            .ToArray();
        var contentId = Elements(root, "uniqueid").FirstOrDefault(element =>
            string.Equals(element.Attribute("type")?.Value, "cid", StringComparison.OrdinalIgnoreCase));

        var metadata = new MovieMetadata
        {
            Id = FirstNonEmpty(ChildValue(root, "id"), ScalarText(uniqueId)),
            ContentId = FirstNonEmpty(ScalarText(contentId), ScalarText(uniqueId)),
            Title = ChildValue(root, "title"),
            OriginalTitle = ChildValue(root, "originaltitle"),
            ReleaseDate = FirstNonEmpty(ChildValue(root, "premiered"), ChildValue(root, "releasedate")),
            RuntimeMinutes = ChildValue(root, "runtime"),
            Maker = ChildValue(root, "studio"),
            Director = JoinValues(Elements(root, "director").Select(ScalarText)),
            Plot = ChildValue(root, "plot"),
            Rating = ChildValue(root, "rating"),
            GenresText = JoinValues(Elements(root, "genre").Select(ScalarText)),
            Actors = actors,
            ActorsText = JoinValues(actors.Select(actor => actor.Name)),
            Label = FindPrefixedTag(tags, "Label:"),
            SourceUrl = ChildValue(root, "website"),
            SourceName = "local-nfo",
            SourceDisplayName = "本地 NFO"
        };
        var diagnostics = new List<string>();
        if (string.IsNullOrWhiteSpace(metadata.Id))
        {
            diagnostics.Add("NFO 未包含 id 或 uniqueid。");
        }
        if (string.IsNullOrWhiteSpace(metadata.Title))
        {
            diagnostics.Add("NFO 未包含 title。");
        }

        return new LocalMetadataBundle(
            sidecars with { NfoPath = nfoPath },
            metadata,
            document,
            Convert.ToHexString(SHA256.HashData(nfoBytes)),
            HasUnknownXml(document),
            diagnostics);
    }

    private static bool HasUnknownXml(XDocument document)
    {
        if (document.DescendantNodes().Any(node => node is XComment or XProcessingInstruction))
        {
            return true;
        }

        foreach (var element in document.Descendants())
        {
            if (string.Equals(element.Name.LocalName, "tag", StringComparison.OrdinalIgnoreCase) &&
                ScalarText(element).StartsWith("Series:", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (element.Name.Namespace != document.Root!.Name.Namespace || !StandardElementNames.Contains(element.Name.LocalName))
            {
                return true;
            }

            foreach (var attribute in element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
            {
                if (element == document.Root || IsExtensionAttribute(attribute))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string JoinValues(IEnumerable<string?> values) =>
        string.Join(", ", values
            .Select(Normalize)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase));

    private static string FindPrefixedTag(IEnumerable<string> tags, string prefix)
    {
        var value = tags.FirstOrDefault(tag => tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return value is null ? string.Empty : value[prefix.Length..].Trim();
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.Select(Normalize).FirstOrDefault(value => value.Length > 0) ?? string.Empty;

    private static string Normalize(string? value) => value?.Trim() ?? string.Empty;
}
