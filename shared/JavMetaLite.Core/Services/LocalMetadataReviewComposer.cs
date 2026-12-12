using JavMetaLite.Core.Models;

namespace JavMetaLite.Core.Services;

public static class LocalMetadataReviewComposer
{
    public static LocalMetadataReviewComposition CreateLocal(MovieMetadata localMetadata)
    {
        ArgumentNullException.ThrowIfNull(localMetadata);

        var source = localMetadata.Copy();
        return new LocalMetadataReviewComposition(source.Copy(), [source]);
    }

    public static LocalMetadataReviewComposition ComposeWithOnline(
        MovieMetadata localSource,
        MovieMetadata onlinePreferred,
        IEnumerable<MovieMetadata> onlineSources)
    {
        ArgumentNullException.ThrowIfNull(localSource);
        ArgumentNullException.ThrowIfNull(onlinePreferred);
        ArgumentNullException.ThrowIfNull(onlineSources);

        var local = localSource.Copy();
        var online = onlinePreferred.Copy();
        var metadata = MetadataMerger.Merge(online, local);

        // Actors are one selectable field. Do not silently union online actors into
        // the selected source before the user explicitly chooses another candidate.
        if (!string.IsNullOrWhiteSpace(online.ActorsText))
        {
            metadata.Actors = online.Actors;
        }
        else if (!string.IsNullOrWhiteSpace(local.ActorsText))
        {
            metadata.Actors = local.Actors;
        }

        var sources = new List<MovieMetadata>();
        var sourceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in onlineSources)
        {
            if (source is null)
            {
                continue;
            }

            var snapshot = source.Copy();
            if (sourceNames.Add(GetSourceKey(snapshot)))
            {
                sources.Add(snapshot);
            }
        }

        if (sources.Count == 0)
        {
            sources.Add(online);
            sourceNames.Add(GetSourceKey(online));
        }

        if (sourceNames.Add(GetSourceKey(local)))
        {
            sources.Add(local);
        }

        return new LocalMetadataReviewComposition(metadata, sources);
    }

    private static string GetSourceKey(MovieMetadata metadata) =>
        string.IsNullOrWhiteSpace(metadata.SourceName)
            ? metadata.SourceDisplayName.Trim()
            : metadata.SourceName.Trim();
}
