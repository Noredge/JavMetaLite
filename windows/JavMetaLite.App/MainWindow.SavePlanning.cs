using System.IO;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;

namespace JavMetaLite.App;

public partial class MainWindow
{
    // The worker thread treats Job as an opaque key. All mutable review state
    // is captured on the dispatcher before we start scanning and hashing files.
    private sealed record SaveReview(MovieJob Job, long Revision, string[] Videos, MovieMetadata? Metadata,
        LocalSaveContext Context, LocalSidecarPaths? Loaded, MovieSaveConfiguration? Configuration, string? Issue);

    private sealed class SavePreparation
    {
        internal List<BatchSavePreviewItem> Items { get; } = [];
        internal List<BatchSavePreviewIssue> Issues { get; } = [];
        internal List<(MovieJob Job, Exception Error)> Errors { get; } = [];
        internal Dictionary<MovieJob, string[]> Inputs { get; } = [];

        internal void ProtectSecondaryInputs(IReadOnlyList<BatchSavePreviewItem> parts)
        {
            // Combined parts deliberately share the first job's review. Unique
            // sidecars of secondary jobs are still protected as separate inputs.
            var primary = Inputs[parts[0].Job].ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var part in parts.Skip(1))
            {
                var video = part.Plan.SourceVideoPath;
                Inputs[part.Job] = Inputs[part.Job].Where(path =>
                    !StringComparer.OrdinalIgnoreCase.Equals(path, video) && !primary.Contains(path)).ToArray();
            }
        }
    }

    private async Task<SavePreparation?> PrepareSavesAsync(IReadOnlyList<MovieJob> selected)
    {
        var requested = selected.ToHashSet();
        var reviews = selected.Concat(_movieQueue.Where(job => !requested.Contains(job))).Select(job =>
        {
            var issue = job.VideoPath is null ? "Error.SelectVideo" :
                job.LocalNfoSaveBlocked ? "Error.LocalNfoBlocked" :
                job.SaveConfiguration is null ? "Error.MissingJobSaveConfiguration" : null;
            return new SaveReview(job, job.ReviewRevision, job.VideoPaths.ToArray(),
                requested.Contains(job) ? job.Metadata.Copy() : null, job.CreateLocalSaveContext(),
                _jobLoadResults.GetValueOrDefault(job)?.Sidecars, job.SaveConfiguration,
                issue is null ? null : LocalizationService.Get(issue));
        }).ToArray();

        var reimport = LocalizationService.Get("Error.ReimportNfo");
        SavePreparation? result = null;
        await RunBusyAsync(LocalizationService.Get("Progress.Preparing"), async () =>
        {
            var token = CurrentOperationToken;
            var prepared = await Task.Run(() => PrepareSaves(reviews, reimport, token), token);
            token.ThrowIfCancellationRequested();
            // WPF resource lookup belongs to the dispatcher.
            foreach (var (job, error) in prepared.Errors)
                prepared.Issues.Add(new(job, GetLocalizedExceptionMessage(error)));
            result = prepared;
        });
        if (result is null || _closeRequested) return null;
        if (reviews.Any(review => review.Metadata is not null && review.Job.ReviewRevision != review.Revision))
        {
            ShowError(LocalizationService.Get("Error.ReviewChanged"));
            return null;
        }
        return result;
    }

    private static SavePreparation PrepareSaves(SaveReview[] reviews, string reimport, CancellationToken token)
    {
        var result = new SavePreparation();
        var inventory = new LocalSidecarInventoryScope();
        var relevant = reviews.Where(review => review.Metadata is not null)
            .SelectMany(review => review.Videos).Select(Path.GetDirectoryName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var review in reviews)
        {
            token.ThrowIfCancellationRequested();
            var paths = new HashSet<string>(review.Videos, StringComparer.OrdinalIgnoreCase);
            void Protect(LocalSidecarPaths? sidecars)
            {
                if (sidecars is null) return;
                if (sidecars.NfoPath is { } nfo) paths.Add(nfo);
                if (sidecars.PosterPath is { } poster) paths.Add(poster);
                if (sidecars.FanartPath is { } fanart) paths.Add(fanart);
                paths.UnionWith(sidecars.ExtrafanartPaths);
            }

            Protect(review.Loaded);
            Protect(review.Context.MetadataBundle?.Sidecars);
            paths.UnionWith(review.Context.LocalExtrafanartPaths);
            if (review.Context.LocalArtwork?.LocalPosterPath is { } localPoster) paths.Add(localPoster);
            if (review.Context.LocalArtwork?.LocalFanartPath is { } localFanart) paths.Add(localFanart);
            try
            {
                // Selected jobs come first. Only rescan other jobs if one of
                // the plans could touch their directory.
                LocalSidecarPaths? current = null;
                if (review.Videos.Length > 0 && relevant.Contains(Path.GetDirectoryName(review.Videos[0])) &&
                    File.Exists(review.Videos[0]))
                {
                    var set = MovieFileSet.Create(review.Videos);
                    current = LocalSidecarLocator.Locate(set.PrimaryPath, set.MovieBaseName, set.UsesMultipartNaming, inventory, token);
                    Protect(current);
                }
                if (review.Metadata is null) continue;
                if (review.Issue is not null)
                {
                    result.Issues.Add(new(review.Job, review.Issue));
                    continue;
                }
                if (!StringComparer.OrdinalIgnoreCase.Equals(current?.NfoPath, review.Context.MetadataBundle?.Sidecars.NfoPath))
                {
                    result.Issues.Add(new(review.Job, reimport));
                    continue;
                }
                var config = review.Configuration!;
                var plan = FileOrganizationService.BuildPlan(review.Videos, review.Metadata,
                    config.SaveOptions, config.OrganizationOptions, review.Context, token);
                relevant.Add(plan.TargetDirectory);
                result.Items.Add(new(review.Job, plan, review.Revision));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) when (review.Metadata is not null)
            {
                AppLog.Warning("保存预检失败", error);
                result.Errors.Add((review.Job, error));
            }
            finally { result.Inputs[review.Job] = paths.ToArray(); }
        }
        inventory.ValidateReusedDirectories(token);
        return result;
    }
}
