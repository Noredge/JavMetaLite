using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using JavMetaLite.Core.Models;
using static JavMetaLite.Core.Services.NfoXmlFields;

namespace JavMetaLite.Core.Services;

public static class NfoRoundTripWriter
{
    public static XDocument CreateUpdatedDocument(
        LocalMetadataBundle bundle,
        MovieMetadata metadata,
        bool updatePosterReference,
        string? posterFileName,
        bool updateFanartReference,
        string? fanartFileName,
        bool includeIdInTitle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(metadata);

        var document = bundle.CloneOriginalDocument();
        var root = document.Root
            ?? throw new InvalidDataException("NFO 缺少 <movie> 根元素。");
        if (!string.Equals(root.Name.LocalName, "movie", StringComparison.Ordinal))
        {
            throw new InvalidDataException("NFO 根元素必须是 <movie>。");
        }

        var original = bundle.Metadata;
        var canonicalId = MovieIdParser.Normalize(metadata.Id);
        var jellyfinTitle = JellyfinTitleFormatter.Format(canonicalId, metadata.Title, includeIdInTitle);
        UpdateScalarWhenChanged(root, "title", original.Title, jellyfinTitle);
        UpdateScalarWhenChanged(root, "originaltitle", original.OriginalTitle, metadata.OriginalTitle);
        if (Changed(original.Id, canonicalId))
        {
            SetScalar(root, "id", canonicalId);
        }
        UpdateUniqueIds(root, metadata, canonicalId);
        if (Changed(original.ReleaseDate, metadata.ReleaseDate))
        {
            SetScalar(root, "premiered", metadata.ReleaseDate);
            SetScalar(root, "releasedate", metadata.ReleaseDate);
            SetScalar(root, "year", ExtractYear(metadata.ReleaseDate));
        }
        UpdateScalarWhenChanged(root, "runtime", original.RuntimeMinutes, metadata.RuntimeMinutes);
        UpdateScalarWhenChanged(root, "studio", original.Maker, metadata.Maker);
        if (Changed(original.Director, metadata.Director))
        {
            SetRepeated(root, "director", SplitList(metadata.Director));
        }
        UpdateScalarWhenChanged(root, "plot", original.Plot, metadata.Plot);
        UpdateScalarWhenChanged(root, "rating", original.Rating, metadata.Rating);
        if (Changed(original.GenresText, metadata.GenresText))
        {
            SetRepeated(root, "genre", SplitList(metadata.GenresText));
        }
        if (Changed(original.ActorsText, metadata.ActorsText) || !ActorsEqual(original.Actors, metadata.Actors))
        {
            SetActors(root, metadata);
        }
        if (Changed(original.Label, metadata.Label))
        {
            SetPrefixedTag(root, "Label:", metadata.Label);
        }
        if (updatePosterReference)
        {
            SetPosterReference(root, posterFileName);
        }
        if (updateFanartReference)
        {
            SetFanartReference(root, fanartFileName);
        }
        UpdateScalarWhenChanged(root, "website", original.SourceUrl, metadata.SourceUrl);
        return document;
    }

    public static bool HasChanges(
        LocalMetadataBundle bundle,
        MovieMetadata metadata,
        bool updatePosterReference,
        string? posterFileName,
        bool updateFanartReference,
        string? fanartFileName,
        bool includeIdInTitle) =>
        !XNode.DeepEquals(
            bundle.CloneOriginalDocument(),
            CreateUpdatedDocument(
                bundle,
                metadata,
                updatePosterReference,
                posterFileName,
                updateFanartReference,
                fanartFileName,
                includeIdInTitle));

    public static Task WriteAsync(
        string destinationPath,
        LocalMetadataBundle bundle,
        MovieMetadata metadata,
        bool updatePosterReference,
        string? posterFileName,
        bool updateFanartReference,
        string? fanartFileName,
        bool includeIdInTitle,
        bool overwrite,
        CancellationToken cancellationToken = default) =>
        WriteWithHashAsync(destinationPath, bundle, metadata, updatePosterReference, posterFileName,
            updateFanartReference, fanartFileName, includeIdInTitle, overwrite, cancellationToken);

    internal static async Task<string> WriteWithHashAsync(
        string destinationPath, LocalMetadataBundle bundle, MovieMetadata metadata,
        bool updatePosterReference, string? posterFileName, bool updateFanartReference, string? fanartFileName,
        bool includeIdInTitle, bool overwrite, CancellationToken cancellationToken)
    {
        if (File.Exists(destinationPath) && !overwrite)
        {
            throw new IOException($"NFO 已存在：{destinationPath}");
        }

        var document = CreateUpdatedDocument(
            bundle,
            metadata,
            updatePosterReference,
            posterFileName,
            updateFanartReference,
            fanartFileName,
            includeIdInTitle);
        var directory = Path.GetDirectoryName(destinationPath)
            ?? throw new InvalidOperationException("无法确定 NFO 输出目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(
            directory,
            $".jml-nfo-{Guid.NewGuid():N}.tmp");
        try
        {
            using var sha = SHA256.Create();
            var settings = new XmlWriterSettings
            {
                Async = true,
                Encoding = new UTF8Encoding(false),
                Indent = false,
                NewLineHandling = NewLineHandling.None
            };
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous))
            await using (var hashed = new CryptoStream(stream, sha, CryptoStreamMode.Write, leaveOpen: true))
            await using (var writer = XmlWriter.Create(hashed, settings))
            {
                cancellationToken.ThrowIfCancellationRequested();
                document.Save(writer);
                await writer.FlushAsync();
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destinationPath, overwrite);
            return Convert.ToHexString(sha.Hash!);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static void UpdateUniqueIds(XElement root, MovieMetadata metadata, string canonicalId)
    {
        var uniqueIds = Elements(root, "uniqueid").ToList();
        var canonical = uniqueIds.FirstOrDefault(element => string.Equals(
            element.Attribute("type")?.Value,
            "javnumber",
            StringComparison.OrdinalIgnoreCase));
        if (canonicalId.Length == 0)
        {
            if (canonical is not null)
            {
                RemoveScalar(canonical);
            }
            return;
        }

        if (canonical is null)
        {
            canonical = NewElement(root, "uniqueid");
            root.Add(canonical);
        }
        canonical.SetAttributeValue("type", "javnumber");
        canonical.SetAttributeValue("default", "true");
        SetTextPreservingAttributes(canonical, canonicalId);

        foreach (var other in Elements(root, "uniqueid").Where(element => !ReferenceEquals(element, canonical)))
        {
            if (string.Equals(other.Attribute("default")?.Value, "true", StringComparison.OrdinalIgnoreCase))
            {
                other.SetAttributeValue("default", null);
            }
        }

        var contentId = Normalize(metadata.ContentId);
        var providerName = NormalizeProviderName(metadata.SourceName);
        if (contentId.Length == 0 ||
            contentId.Equals(canonicalId, StringComparison.OrdinalIgnoreCase) ||
            providerName.Equals("javnumber", StringComparison.OrdinalIgnoreCase) ||
            providerName.Equals("local-nfo", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var sourceId = Elements(root, "uniqueid").FirstOrDefault(element => string.Equals(
            element.Attribute("type")?.Value,
            providerName,
            StringComparison.OrdinalIgnoreCase));
        if (sourceId is null)
        {
            sourceId = NewElement(root, "uniqueid");
            root.Add(sourceId);
        }
        sourceId.SetAttributeValue("type", providerName);
        sourceId.SetAttributeValue("default", null);
        SetTextPreservingAttributes(sourceId, contentId);
    }

    private static void SetScalar(XElement root, string localName, string? value)
    {
        var elements = Elements(root, localName).ToList();
        var normalized = Normalize(value);
        if (normalized.Length == 0)
        {
            foreach (var element in elements)
            {
                RemoveScalar(element);
            }
            return;
        }

        var target = elements.FirstOrDefault();
        if (target is null)
        {
            target = NewElement(root, localName);
            root.Add(target);
        }
        SetTextPreservingAttributes(target, normalized);
        foreach (var duplicate in elements.Skip(1))
        {
            RemoveScalar(duplicate);
        }
    }

    private static void UpdateScalarWhenChanged(
        XElement root,
        string localName,
        string? originalValue,
        string? updatedValue)
    {
        if (Changed(originalValue, updatedValue))
        {
            SetScalar(root, localName, updatedValue);
        }
    }

    private static void SetRepeated(XElement root, string localName, IReadOnlyList<string> values)
    {
        var existing = Elements(root, localName).ToList();
        for (var index = 0; index < values.Count; index++)
        {
            var element = index < existing.Count
                ? existing[index]
                : NewElement(root, localName);
            SetTextPreservingAttributes(element, values[index]);
            if (index >= existing.Count)
            {
                root.Add(element);
            }
        }
        foreach (var extra in existing.Skip(values.Count))
        {
            RemoveScalar(extra);
        }
    }

    private static void SetActors(XElement root, MovieMetadata metadata)
    {
        var names = SplitList(metadata.ActorsText);
        // The editor displays each name once. Keep additional roles with that
        // name, and leave unrecognized records with no editable name untouched.
        var existing = Elements(root, "actor").Where(actor => ChildValue(actor, "name").Length > 0).ToList();
        var available = existing.ToLookup(element => ChildValue(element, "name"), StringComparer.OrdinalIgnoreCase);
        var ordered = new List<XElement>(names.Count);
        foreach (var name in names)
        {
            // Move the whole record with the person, including unknown attributes, roles and artwork.
            var originals = available[name];
            var actor = originals.FirstOrDefault() is { } original ? new XElement(original) : NewElement(root, "actor");
            if (ChildValue(actor, "name") != name)
                SetChildScalar(actor, "name", name, preserveWhenEmpty: false);
            var imageUrl = metadata.Actors.FirstOrDefault(item => string.Equals(
                item.Name,
                name,
                StringComparison.OrdinalIgnoreCase))?.ImageUrl;
            if (Uri.TryCreate(imageUrl, UriKind.Absolute, out _) && ChildValue(actor, "thumb") != imageUrl)
            {
                SetChildScalar(actor, "thumb", imageUrl, preserveWhenEmpty: false);
            }
            ordered.Add(actor);
            ordered.AddRange(originals.Skip(1).Select(other => new XElement(other)));
        }

        // Fill the original slots so comments and other metadata keep their relative positions.
        if (existing.Count == 0)
        {
            root.Add(ordered);
            return;
        }
        existing[^1].AddAfterSelf(ordered.Skip(existing.Count));
        for (var i = 0; i < existing.Count; i++)
            if (i < ordered.Count) existing[i].ReplaceWith(ordered[i]);
            else existing[i].Remove();
    }

    private static void SetPrefixedTag(XElement root, string prefix, string? value)
    {
        var matching = Elements(root, "tag")
            .Where(element => ScalarText(element).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var normalized = Normalize(value);
        if (normalized.Length == 0)
        {
            foreach (var element in matching)
            {
                RemoveScalar(element);
            }
            return;
        }

        var target = matching.FirstOrDefault();
        if (target is null)
        {
            target = NewElement(root, "tag");
            root.Add(target);
        }
        SetTextPreservingAttributes(target, $"{prefix} {normalized}");
        foreach (var duplicate in matching.Skip(1))
        {
            RemoveScalar(duplicate);
        }
    }

    private static void SetPosterReference(XElement root, string? fileName)
    {
        var posterThumbs = Elements(root, "thumb")
            .Where(element => string.Equals(
                element.Attribute("aspect")?.Value,
                "poster",
                StringComparison.OrdinalIgnoreCase))
            .ToList();
        var normalized = Normalize(fileName);
        if (normalized.Length == 0)
        {
            foreach (var thumb in posterThumbs)
            {
                RemoveScalar(thumb);
            }
            return;
        }

        var target = posterThumbs.FirstOrDefault();
        if (target is null)
        {
            target = NewElement(root, "thumb");
            target.SetAttributeValue("aspect", "poster");
            root.Add(target);
        }
        SetTextPreservingAttributes(target, normalized);
        foreach (var duplicate in posterThumbs.Skip(1))
        {
            RemoveScalar(duplicate);
        }
    }

    private static void SetFanartReference(XElement root, string? fileName)
    {
        var fanarts = Elements(root, "fanart").ToList();
        var normalized = Normalize(fileName);
        if (normalized.Length == 0)
        {
            foreach (var fanart in fanarts)
            {
                RemoveFanartReference(fanart);
            }
            return;
        }

        var target = fanarts.FirstOrDefault();
        if (target is null)
        {
            target = NewElement(root, "fanart");
            root.Add(target);
        }
        SetChildScalar(target, "thumb", normalized, preserveWhenEmpty: false);
        foreach (var duplicate in fanarts.Skip(1))
        {
            RemoveFanartReference(duplicate);
        }
    }

    private static void RemoveFanartReference(XElement fanart)
    {
        // A removed reference can still contain plugin data under <thumb>
        // or beside it. Drop the container only after its children are gone.
        foreach (var thumb in Elements(fanart, "thumb").ToList()) RemoveScalar(thumb);
        if (!fanart.HasElements) RemoveScalar(fanart);
    }

    private static void SetChildScalar(
        XElement parent,
        string localName,
        string? value,
        bool preserveWhenEmpty)
    {
        var children = Elements(parent, localName).ToList();
        var normalized = Normalize(value);
        if (normalized.Length == 0)
        {
            if (!preserveWhenEmpty)
            {
                foreach (var child in children)
                {
                    RemoveScalar(child);
                }
            }
            return;
        }

        var target = children.FirstOrDefault();
        if (target is null)
        {
            target = NewElement(parent, localName);
            parent.Add(target);
        }
        SetTextPreservingAttributes(target, normalized);
        foreach (var duplicate in children.Skip(1))
        {
            RemoveScalar(duplicate);
        }
    }

    private static IReadOnlyList<string> SplitList(string? value) =>
        (value ?? string.Empty)
            .Split([',', '，', ';', '；', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static XElement NewElement(XElement parent, string localName) =>
        new(parent.Name.Namespace + localName);

    private static string ExtractYear(string? releaseDate) =>
        DateTime.TryParse(releaseDate, out var date) ? date.Year.ToString() : string.Empty;

    private static string FirstNonEmpty(params string?[] values) =>
        values.Select(Normalize).FirstOrDefault(value => value.Length > 0) ?? string.Empty;

    private static string Normalize(string? value) => value?.Trim() ?? string.Empty;

    private static bool Changed(string? original, string? updated) =>
        !string.Equals(Normalize(original), Normalize(updated), StringComparison.Ordinal);

    private static bool ActorsEqual(
        IReadOnlyList<ActorMetadata> left,
        IReadOnlyList<ActorMetadata> right) =>
        left.Count == right.Count && left.Zip(right).All(pair =>
            string.Equals(pair.First.Name, pair.Second.Name, StringComparison.Ordinal) &&
            string.Equals(pair.First.ImageUrl, pair.Second.ImageUrl, StringComparison.Ordinal));

    private static string NormalizeProviderName(string? sourceName)
    {
        var normalized = new string((sourceName ?? "manual")
            .Where(character => char.IsLetterOrDigit(character) || character is '_' or '-')
            .ToArray())
            .ToLowerInvariant();
        return string.IsNullOrWhiteSpace(normalized) ? "manual" : normalized;
    }
}
