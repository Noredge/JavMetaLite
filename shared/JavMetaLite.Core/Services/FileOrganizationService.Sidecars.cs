using JavMetaLite.Core.Models;

namespace JavMetaLite.Core.Services;

internal sealed class PreviewFileChangedException(string path, string reason) : IOException($"{reason}: {path}")
{
    internal string FilePath { get; } = path;
}

public sealed partial class FileOrganizationService
{
    private static bool HasOtherMovie(string directory, IReadOnlyList<VideoFileTransfer> videos)
    {
        if (!Directory.Exists(directory)) return false;
        var ownPaths = videos.SelectMany(video => new[] { video.SourcePath, video.TargetPath })
            .ToHashSet(FileSystemPathSemantics.PathComparer);
        return Directory.EnumerateFiles(directory)
            .Any(path => VideoFileSupport.HasSupportedExtension(path) && !ownPaths.Contains(path));
    }

    private static string? SharedStillConflict(SavePlan plan)
    {
        var source = Path.GetDirectoryName(plan.SourceVideoPath)!;
        var sourceStills = Path.Combine(source, "extrafanart");
        var targetStills = Path.Combine(plan.TargetDirectory, "extrafanart");
        var retiring = plan.SourcePathsToRetire.Any(path => PathsEqual(Path.GetDirectoryName(path)!, sourceStills));
        var writing = plan.PreviewTargetExpectations.Any(target => PathsEqual(Path.GetDirectoryName(target.Path)!, targetStills));
        if (retiring && HasOtherMovie(source, plan.VideoTransfers))
            return $"多部影片共用剧照目录，请使用独立的番号文件夹：{sourceStills}";
        if (writing && HasOtherMovie(plan.TargetDirectory, plan.VideoTransfers))
            return $"多部影片共用剧照目录，请使用独立的番号文件夹：{targetStills}";
        return null;
    }

    private static void ValidateStillOwnership(SavePlan plan)
    {
        if (SharedStillConflict(plan) is { } conflict) throw new IOException(conflict);
    }

    private static TargetFileExpectation[] CaptureOutputTargets(IEnumerable<string> generated,
        IEnumerable<LocalSidecarTransfer> transfers, IReadOnlyDictionary<string, SourceFileExpectation> sources,
        IEnumerable<string> overwriteConflicts, CancellationToken token)
    {
        var comparer = FileSystemPathSemantics.PathComparer;
        var conflicts = overwriteConflicts.ToHashSet(comparer);
        return generated.Concat(transfers.Select(transfer => transfer.DestinationPath))
            .Distinct(comparer).Select(path =>
            {
                token.ThrowIfCancellationRequested();
                FileSystemPathSemantics.ValidateCanonicalPath(path);
                FileSystemPathSemantics.ValidateUnambiguousPath(path);
                var exists = File.Exists(path);
                if (exists != conflicts.Contains(path) || new FileInfo(path).LinkTarget is not null)
                    throw new PreviewFileChangedException(path, "Target occupancy changed while preparing preview");
                var hash = exists ? sources.GetValueOrDefault(path)?.ExpectedSha256 ?? ComputeSha256(path, token) : null;
                return new TargetFileExpectation(path, exists, hash);
            }).ToArray();
    }

    private sealed record StagedSidecar(string StagedPath, string FinalPath, string ExpectedHash);

    private static async Task<List<StagedSidecar>> StageSidecarsAsync(SavePlan plan, SaveResult generated, string root, CancellationToken token)
    {
        await ValidatePreviewFilesAsync(plan, token);
        var staged = new[] { generated.NfoPath, generated.PosterPath, generated.FanartPath }
            .OfType<string>().Concat(generated.ExtrafanartPaths)
            .Select(path => new StagedSidecar(path, Path.Combine(plan.TargetDirectory, Path.GetRelativePath(root, path)),
                generated.GeneratedHashes?[path] ?? throw new IOException("Missing generated file hash: " + path))).ToList();
        foreach (var transfer in plan.SidecarTransfers)
        {
            token.ThrowIfCancellationRequested();
            if (PathsEqual(transfer.SourcePath, transfer.DestinationPath)) continue;
            var relative = Path.GetRelativePath(plan.TargetDirectory, transfer.DestinationPath);
            if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal))
                throw new InvalidOperationException("sidecar 目标超出影片目标目录。");
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(transfer.SourcePath, path, overwrite: false);
            if (!string.Equals(ComputeSha256(path, token), transfer.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new PreviewFileChangedException(transfer.SourcePath, "Sidecar changed during staging");
            staged.Add(new(path, transfer.DestinationPath, transfer.ExpectedSha256));
        }
        if (staged.DistinctBy(item => item.FinalPath, FileSystemPathSemantics.PathComparer).Count() != staged.Count)
            throw new IOException("Multiple outputs would share the same file.");
        return staged;
    }

    private static List<StagedSidecar> CopyStagedSidecars(List<StagedSidecar> staged, string sourceRoot,
        string targetRoot, CancellationToken token)
    {
        Directory.CreateDirectory(targetRoot);
        var copies = new List<StagedSidecar>(staged.Count);
        foreach (var item in staged)
        {
            token.ThrowIfCancellationRequested();
            var copy = Path.Combine(targetRoot, Path.GetRelativePath(sourceRoot, item.StagedPath));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(item.StagedPath, copy, overwrite: false);
            copies.Add(item with { StagedPath = copy });
        }
        return copies;
    }

    private static async Task CommitSidecarsAsync(SavePlan plan, IEnumerable<StagedSidecar> mappings,
        bool allowOverwrite, string stagingRoot, List<(string BackupPath, string OriginalPath)> backups,
        List<TransactionFileOwnership> committed, CreatedOutputDirectories createdDirectories, CancellationToken token)
    {
        foreach (var transfer in plan.VideoTransfers)
        {
            token.ThrowIfCancellationRequested();
            transfer.VerifySource();
        }
        ValidateStillOwnership(plan);
        var comparer = FileSystemPathSemantics.PathComparer;
        var targets = plan.PreviewTargetExpectations.ToDictionary(item => item.Path, comparer);
        var approved = plan.OverwriteConflicts.ToHashSet(comparer);
        foreach (var (staged, final, expectedHash) in mappings)
        {
            token.ThrowIfCancellationRequested();
            if (!targets.TryGetValue(final, out var expected))
                throw new IOException($"Output was not part of the preview: {final}");
            FileSystemPathSemantics.ValidateCanonicalPath(staged);
            // Keep the verified payload open against writers through target
            // validation, lock retries, backup and rename. On Windows the same
            // handle follows the move, including when exFAT changes its file ID.
            using var payload = await FileSharingRetry.RunAsync(() =>
                new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete),
                "capture-ownership", staged, token);
            var ownership = TransactionFileOwnership.Capture(staged, final, stagingRoot, expectedHash);
            // The baseline follows the generated or imported bytes through both
            // staging areas. A later change must never become its own baseline.
            if (!string.Equals(ComputeSha256(payload, token), expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new PreviewFileChangedException(final, "Staged sidecar changed before publication");
            await FileSharingRetry.RunAsync(() => ValidateTargetExpectations([expected], token), "validate-output", final, token);
            createdDirectories.Ensure(Path.GetDirectoryName(final)!);
            // Only back up the exact version explicitly approved in this plan. For
            // absent targets the non-overwriting move itself is the final arbiter.
            if (expected.Exists)
            {
                if (!allowOverwrite || !approved.Contains(final) || expected.ExpectedSha256 is null)
                    throw new IOException($"Output replacement was not approved: {final}");
                var backup = Path.Combine(stagingRoot, "backup", "existing", Path.GetRelativePath(plan.TargetDirectory, final));
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                await FileSharingRetry.MoveAsync(final, backup, token);
                backups.Add((backup, final));
                // Record it first, so a file swapped during the move is restored on failure.
                ValidateTargetExpectations([expected with { Path = backup }], token);
            }

            await ownership.MoveAsync(staged, final, () => committed.Add(ownership), token,
                OperatingSystem.IsWindows() ? payload.SafeFileHandle : null);
        }
    }

    private static async Task RetireSidecarsAsync(SavePlan plan, List<TransactionFileOwnership> committed,
        string root, List<(string BackupPath, string OriginalPath)> backups, CancellationToken token)
    {
        if (plan.SourcePathsToRetire.Count == 0) return;
        var comparer = FileSystemPathSemantics.PathComparer;
        var published = committed.Select(item => item.Path).ToHashSet(comparer);
        var sources = plan.SourceFileExpectations.ToDictionary(item => item.Path, comparer);
        for (var i = 0; i < plan.SourcePathsToRetire.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = plan.SourcePathsToRetire[i];
            if (published.Contains(source)) continue;
            if (!sources.TryGetValue(source, out var expected))
                throw new IOException($"缺少 sidecar 指纹：{source}");
            ValidateSourceExpectations([expected], token);
            var backup = Path.Combine(root, $"sidecar-{i:D2}", Path.GetFileName(source));
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            await FileSharingRetry.MoveAsync(source, backup, token);
            backups.Add((backup, source));
            if (!string.Equals(ComputeSha256(backup, token), expected.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new PreviewFileChangedException(source, "Source changed while preparing its retirement backup");
        }
    }

    private static void CheckSidecarsBeforeCleanup(SavePlan plan, List<TransactionFileOwnership> committed,
        bool hasBackups, CancellationToken token)
    {
        ValidateStillOwnership(plan);
        // A large movie copy can leave published sidecars visible for a long
        // time. Do not discard their originals based on a stale staging hash.
        if (hasBackups)
        {
            foreach (var output in committed)
            {
                output.VerifyIdentityAndMetadata(output.Path);
                if (!string.Equals(ComputeSha256(output.Path, token), output.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new PreviewFileChangedException(output.Path, "Published sidecar changed before cleanup");
                output.VerifyIdentityAndMetadata(output.Path);
            }
        }

        // In-place parts have no move or retirement step to catch a movie
        // replaced while its metadata or artwork was being published.
        foreach (var part in plan.VideoTransfers)
            if (!part.WillMove) part.VerifySource();
    }
}
