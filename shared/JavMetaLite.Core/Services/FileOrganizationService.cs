using System.Security.Cryptography;
using JavMetaLite.Core.Models;

namespace JavMetaLite.Core.Services;

public sealed partial class FileOrganizationService
{
    private readonly OutputService _outputService;
    private readonly Func<string, Task<TemporaryCleanupIssue?>> _cleanupDirectory;
    private readonly Action<string, string>? _afterRollbackQuarantine;

    public FileOrganizationService(OutputService outputService)
        : this(outputService, TemporaryDirectoryCleanup.TryDeleteAsync)
    {
    }

    internal FileOrganizationService(OutputService outputService,
        Func<string, Task<TemporaryCleanupIssue?>> cleanupDirectory,
        Action<string, string>? afterRollbackQuarantine = null)
    {
        _outputService = outputService;
        _cleanupDirectory = cleanupDirectory;
        _afterRollbackQuarantine = afterRollbackQuarantine;
    }

    public static SavePlan BuildPlan(
        string videoPath,
        MovieMetadata metadata,
        SaveOptions saveOptions,
        OrganizationOptions organizationOptions,
        LocalSaveContext? localContext = null,
        CancellationToken cancellationToken = default) =>
        BuildPlan([videoPath], metadata, saveOptions, organizationOptions, localContext, cancellationToken);

    public static SavePlan BuildPlan(
        IEnumerable<string> videoPaths,
        MovieMetadata metadata,
        SaveOptions saveOptions,
        OrganizationOptions organizationOptions,
        LocalSaveContext? localContext = null,
        CancellationToken cancellationToken = default)
        => BuildPlan(MovieFileSet.Create(videoPaths), metadata, saveOptions, organizationOptions, localContext, cancellationToken);

    public static SavePlan BuildConfirmedMultipartPlan(IEnumerable<string> orderedPaths,
        MovieMetadata metadata, SaveOptions saveOptions, OrganizationOptions organizationOptions,
        LocalSaveContext? localContext = null, CancellationToken cancellationToken = default)
        => BuildPlan(MovieFileSet.CreateConfirmedParts(orderedPaths, metadata.Id), metadata, saveOptions,
            new OrganizationOptions(organizationOptions.TargetMode, true,
                organizationOptions.CustomRootDirectory, organizationOptions.CrossVolumeVerification), localContext, cancellationToken);

    private static SavePlan BuildPlan(MovieFileSet fileSet, MovieMetadata metadata,
        SaveOptions saveOptions, OrganizationOptions organizationOptions, LocalSaveContext? localContext, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        metadata = metadata.Copy();
        foreach (var sourcePath in fileSet.VideoPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileSystemPathSemantics.ValidateUnambiguousPath(sourcePath);
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException("找不到所选影片分段。", sourcePath);
            }
        }

        var sourceVideoPath = fileSet.PrimaryPath;
        ValidateOutputs(saveOptions);
        var effectiveOrganizationOptions = OrganizationPathPlanner.ResolveEffectiveOptions(
            organizationOptions,
            fileSet.UsesMultipartNaming);
        var outputNamingMode = fileSet.UsesMultipartNaming
            ? OutputNamingMode.MovieFolder
            : OutputNamingMode.VideoBase;
        var pathPlan = OrganizationPathPlanner.Resolve(
            sourceVideoPath,
            metadata.Id,
            effectiveOrganizationOptions);
        var sourceDirectory = pathPlan.SourceDirectory;
        var targetDirectory = pathPlan.TargetDirectory;
        // Original folders and explicitly selected custom roots are containers;
        // they are not renamed or replaced. Validate their actual metadata name
        // without enumerating a parent the user did not select. Every file target
        // and any created/relocated movie directory retains the full alias check.
        if (PathsEqual(sourceDirectory, targetDirectory) ||
            pathPlan.UsesCustomRoot && Directory.Exists(targetDirectory) && PathsEqual(targetDirectory, pathPlan.TargetRootDirectory))
            FileSystemPathSemantics.ValidateExistingContainer(targetDirectory);
        else FileSystemPathSemantics.ValidateUnambiguousPath(targetDirectory);
        var targetBaseName = fileSet.UsesMultipartNaming && !effectiveOrganizationOptions.RenameVideo
            ? fileSet.MovieBaseName
            : pathPlan.TargetBaseName;
        var videoTransfers = fileSet.Parts.Select(part =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetFileName = fileSet.UsesMultipartNaming
                ? effectiveOrganizationOptions.RenameVideo
                    ? $"{targetBaseName}-cd{part.PartNumber}{Path.GetExtension(part.Path)}"
                    : Path.GetFileName(part.Path)
                : targetBaseName + Path.GetExtension(part.Path);
            var targetPath = Path.Combine(targetDirectory, targetFileName);
            FileSystemPathSemantics.ValidateUnambiguousPath(targetPath);
            return new VideoFileTransfer(
                part.Path,
                targetPath,
                part.PartNumber,
                OrganizationPathPlanner.RequiresVerifiedCopy(part.Path, targetPath))
            {
                PreviewSource = VideoSourceSnapshot.Capture(part.Path)
            };
        }).ToArray();
        var targetVideoPath = videoTransfers[0].TargetPath;
        var outputAnchorPath = Path.Combine(
            targetDirectory,
            targetBaseName + Path.GetExtension(sourceVideoPath));

        var changes = new List<PlannedFileChange>();
        var overwriteConflicts = new List<string>();
        var blockingConflicts = new List<string>();
        var transfers = new List<LocalSidecarTransfer>();
        var expectations = new Dictionary<string, SourceFileExpectation>(FileSystemPathSemantics.PathComparer);
        var retirePaths = new List<string>();

        if (pathPlan.UsesCustomRoot && File.Exists(pathPlan.TargetRootDirectory))
        {
            blockingConflicts.Add($"自定义目标根目录路径已被文件占用：{pathPlan.TargetRootDirectory}");
        }
        else if (pathPlan.UsesCustomRoot && !Directory.Exists(pathPlan.TargetRootDirectory))
        {
            blockingConflicts.Add(
                $"自定义目标根目录当前不可用，程序不会自动创建该根目录：{pathPlan.TargetRootDirectory}");
        }
        if (File.Exists(targetDirectory))
        {
            blockingConflicts.Add($"目标文件夹路径已被文件占用：{targetDirectory}");
        }
        else if (!Directory.Exists(targetDirectory))
        {
            changes.Add(new PlannedFileChange(
                PlannedChangeKind.CreateFolder,
                "创建番号文件夹",
                targetDirectory));
        }

        foreach (var videoTransfer in videoTransfers.Where(transfer => transfer.WillMove))
        {
            var partSourceDirectory = Path.GetDirectoryName(videoTransfer.SourcePath)!;
            var directoryChanges = !PathsEqual(partSourceDirectory, targetDirectory);
            var nameChanges = !Path.GetFileName(videoTransfer.SourcePath)
                .Equals(Path.GetFileName(videoTransfer.TargetPath), StringComparison.OrdinalIgnoreCase);
            var kind = videoTransfer.RequiresVerifiedCopy
                ? effectiveOrganizationOptions.CrossVolumeVerification is CrossVolumeVerificationMode.FullSha256
                    ? PlannedChangeKind.CopyAndVerifyVideo
                    : PlannedChangeKind.CopyVideo
                : directoryChanges && nameChanges
                    ? PlannedChangeKind.MoveAndRenameVideo
                    : directoryChanges
                        ? PlannedChangeKind.MoveVideo
                        : PlannedChangeKind.RenameVideo;
            var description = kind switch
            {
                PlannedChangeKind.CopyAndVerifyVideo => "安全复制并校验影片，成功后移除来源",
                PlannedChangeKind.CopyVideo => "快速复制影片并复核文件身份、大小和修改时间，成功后移除来源",
                PlannedChangeKind.MoveAndRenameVideo => "移动并重命名影片",
                PlannedChangeKind.MoveVideo => "移动影片",
                _ => "重命名影片"
            };
            var blocked = File.Exists(videoTransfer.TargetPath) || Directory.Exists(videoTransfer.TargetPath);
            changes.Add(new PlannedFileChange(
                kind,
                description,
                videoTransfer.TargetPath,
                videoTransfer.SourcePath,
                false,
                blocked));
            if (blocked)
            {
                blockingConflicts.Add($"目标影片已经存在，软件不会覆盖影片：{videoTransfer.TargetPath}");
            }
        }

        foreach (var path in localContext?.MetadataBundle?.Sidecars is { } localSidecars
                     ? new[] { localSidecars.NfoPath, localSidecars.PosterPath, localSidecars.FanartPath } : [])
            if (path is not null) FileSystemPathSemantics.ValidateUnambiguousPath(path);
        var localBundle = localContext?.MetadataBundle;
        if (localBundle is not null && !fileSet.VideoPaths.Any(path =>
                PathsEqual(localBundle.Sidecars.VideoPath, path)))
        {
            throw new InvalidOperationException("本地 NFO 上下文不属于当前影片，请重新选择影片。");
        }

        // Reject a newly introduced direct link before canonicalization can hide it.
        foreach (var path in new[] { localContext?.LocalArtwork?.LocalPosterPath, localContext?.LocalArtwork?.LocalFanartPath }
                     .Concat(localContext?.LocalExtrafanartPaths ?? []).Where(path => !string.IsNullOrWhiteSpace(path)))
            FileSystemPathSemantics.ValidateUnambiguousPath(path!);
        var localNfoPath = NormalizePath(localBundle?.Sidecars.NfoPath);
        var localPosterPath = NormalizePath(localContext?.LocalArtwork?.LocalPosterPath);
        var localFanartPath = NormalizePath(localContext?.LocalArtwork?.LocalFanartPath);
        var localExtrafanartPaths = localContext?.LocalExtrafanartPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(FileSystemPathSemantics.CanonicalizePath)
            .Distinct(FileSystemPathSemantics.PathComparer)
            .ToArray() ?? [];
        var localExtrafanartSet = localExtrafanartPaths.ToHashSet(FileSystemPathSemantics.PathComparer);
        var canUseOnlineExtrafanart = localContext is null || localContext.CanReplaceLocalExtrafanart;
        var generateExtrafanart = saveOptions.DownloadExtrafanart && canUseOnlineExtrafanart;
        var replaceLocalExtrafanart = generateExtrafanart && saveOptions.ReplaceLocalExtrafanart;
        IReadOnlyList<string>? extrafanartSourceLocations = replaceLocalExtrafanart
            ? metadata.ScreenshotUrls
                .Where(location =>
                    !ArtworkLocationHelper.TryGetLocalPath(location, out var localPath) ||
                    !localExtrafanartSet.Contains(localPath))
                .ToArray()
            : null;
        var sourceExtrafanartDirectory = Path.Combine(sourceDirectory, "extrafanart");
        if (localExtrafanartPaths.Any(path =>
                !PathsEqual(Path.GetDirectoryName(path)!, sourceExtrafanartDirectory)))
        {
            throw new InvalidOperationException("本地 extrafanart 上下文不属于当前影片，请重新选择影片。");
        }
        // Stills are directory-scoped. A sibling can use them without being in
        // the queue. Never infer ownership just because this job was selected.
        var sharedStills = localExtrafanartPaths.Length > 0 &&
            HasOtherMovie(sourceDirectory, videoTransfers);
        AddExpectation(localNfoPath, localBundle?.OriginalNfoSha256, "已载入的本地 NFO", expectations, blockingConflicts, cancellationToken);

        var selectedLocalPair = localContext?.SelectedArtwork?.IsSidecarPair == true;
        var replacePoster = saveOptions.DownloadPoster && !selectedLocalPair;
        var replaceFanart = saveOptions.DownloadFanart && !selectedLocalPair;
        var inPlace = PathsEqual(sourceDirectory, targetDirectory);
        var preserveExistingNames = inPlace && !fileSet.UsesMultipartNaming;
        var folderNfo = string.Equals(Path.GetFileName(localNfoPath), "movie.nfo", StringComparison.OrdinalIgnoreCase);
        var folderArtwork = new[] { localPosterPath, localFanartPath }.Any(path =>
            Path.GetFileNameWithoutExtension(path)?.ToLowerInvariant() is "poster" or "fanart");
        var defaults = OutputFileNames.Create(targetBaseName,
            inPlace && (folderNfo || localNfoPath is null && folderArtwork)
                ? OutputNamingMode.MovieFolder : outputNamingMode);
        string ExistingNameOrDefault(string? path, string fallback)
        {
            if (!preserveExistingNames || path is null) return fallback;
            if (!PathsEqual(Path.GetDirectoryName(path)!, sourceDirectory))
                throw new InvalidOperationException("本地 sidecar 上下文不属于当前影片目录。");
            // Keep directory-scoped names; filename-scoped sidecars still follow an explicit video rename.
            var stem = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            return !pathPlan.TargetBaseName.Equals(Path.GetFileNameWithoutExtension(sourceVideoPath), StringComparison.OrdinalIgnoreCase)
                   && stem is not ("movie" or "poster" or "fanart" or "cover" or "folder" or "default" or "backdrop" or "background" or "art")
                ? fallback : Path.GetFileName(path);
        }
        var outputFileNames = new OutputFileNames(
            ExistingNameOrDefault(localNfoPath, defaults.Nfo),
            ExistingNameOrDefault(localPosterPath, defaults.Poster),
            ExistingNameOrDefault(localFanartPath, defaults.Fanart));
        var targetNfoPath = outputFileNames.Resolve(targetDirectory, outputFileNames.Nfo);
        var targetPosterPath = replacePoster
            ? outputFileNames.Resolve(targetDirectory, outputFileNames.Poster)
            : preserveExistingNames && localPosterPath is not null
                ? outputFileNames.Resolve(targetDirectory, ExistingNameOrDefault(localPosterPath,
                    Path.ChangeExtension(defaults.Poster, Path.GetExtension(localPosterPath))))
            : BuildPreservedTarget(
                localPosterPath,
                targetDirectory,
                targetBaseName,
                "-poster",
                outputNamingMode,
                "poster");
        var targetFanartPath = replaceFanart
            ? outputFileNames.Resolve(targetDirectory, outputFileNames.Fanart)
            : preserveExistingNames && localFanartPath is not null
                ? outputFileNames.Resolve(targetDirectory, ExistingNameOrDefault(localFanartPath,
                    Path.ChangeExtension(defaults.Fanart, Path.GetExtension(localFanartPath))))
            : BuildPreservedTarget(
                localFanartPath,
                targetDirectory,
                targetBaseName,
                "-fanart",
                outputNamingMode,
                "fanart");
        foreach (var path in new[] { replacePoster ? targetPosterPath : null, replaceFanart ? targetFanartPath : null })
        {
            if (path is not null && Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase))
                blockingConflicts.Add($"无法原地编码 WebP 图片，请保留本地图片或保存到新目录：{path}");
        }

        // Files kept at their current names still participate in batch path
        // conflicts. Only read bytes when an operation actually depends on them.
        var imageInputs = new HashSet<string>(FileSystemPathSemantics.PathComparer);
        if (replacePoster || replaceFanart)
            foreach (var source in new[] { metadata.CoverUrl, metadata.FallbackCoverUrl, metadata.PosterUrl })
                if (ArtworkLocationHelper.TryGetLocalPath(source, out var path)) imageInputs.Add(path);
        if (generateExtrafanart)
            foreach (var source in extrafanartSourceLocations ?? metadata.ScreenshotUrls)
                if (ArtworkLocationHelper.TryGetLocalPath(source, out var path)) imageInputs.Add(path);

        void CheckArtwork(string? path, string role, bool changed)
        {
            if (path is null) return;
            cancellationToken.ThrowIfCancellationRequested();
            if (changed || imageInputs.Contains(path) || !File.Exists(path))
                AddExpectation(path, null, $"已载入的本地 {role}", expectations, blockingConflicts, cancellationToken);
        }
        CheckArtwork(localPosterPath, "poster", replacePoster ||
            localPosterPath is not null && targetPosterPath is not null && !PathsEqual(localPosterPath, targetPosterPath));
        CheckArtwork(localFanartPath, "fanart", replaceFanart ||
            localFanartPath is not null && targetFanartPath is not null && !PathsEqual(localFanartPath, targetFanartPath));
        foreach (var path in localExtrafanartPaths)
        {
            if (sharedStills)
                changes.Add(new PlannedFileChange(PlannedChangeKind.KeepFile, "共享剧照保留在原目录", path));
            CheckArtwork(path, "extrafanart", !sharedStills && (!inPlace || generateExtrafanart));
        }

        var updatePosterReference = targetPosterPath is not null &&
            (localBundle is null || replacePoster ||
             !string.Equals(Path.GetFileName(localPosterPath), Path.GetFileName(targetPosterPath), StringComparison.OrdinalIgnoreCase));
        var updateFanartReference = targetFanartPath is not null &&
            (localBundle is null || replaceFanart ||
             !string.Equals(Path.GetFileName(localFanartPath), Path.GetFileName(targetFanartPath), StringComparison.OrdinalIgnoreCase));
        var posterReference = targetPosterPath is null ? null : Path.GetFileName(targetPosterPath);
        var fanartReference = targetFanartPath is null ? null : Path.GetFileName(targetFanartPath);
        var nfoHasManagedChanges = localBundle is null || NfoRoundTripWriter.HasChanges(
            localBundle,
            metadata,
            updatePosterReference,
            posterReference,
            updateFanartReference,
            fanartReference,
            saveOptions.IncludeIdInTitle);
        var generateNfo = saveOptions.WriteNfo && nfoHasManagedChanges;
        var outputOptions = saveOptions with
        {
            WriteNfo = generateNfo,
            DownloadPoster = replacePoster,
            DownloadFanart = replaceFanart,
            DownloadExtrafanart = generateExtrafanart
        };

        if (saveOptions.WriteNfo && generateNfo)
        {
            var targetExists = File.Exists(targetNfoPath);
            var kind = localBundle is not null
                ? PlannedChangeKind.UpdateFile
                : targetExists
                    ? PlannedChangeKind.OverwriteFile
                    : PlannedChangeKind.CreateFile;
            changes.Add(new PlannedFileChange(
                kind,
                localBundle is null
                    ? targetExists ? "覆盖 NFO" : "生成 NFO"
                    : localBundle.HasUnknownXml ? "更新 NFO（保留未知 XML）" : "更新 NFO",
                targetNfoPath,
                localNfoPath,
                targetExists));
            AddOverwriteConflict(targetNfoPath, targetExists, overwriteConflicts);
            AddRetirePath(localNfoPath, targetNfoPath, retirePaths);
        }
        else if (localNfoPath is not null)
        {
            AddPreservedSidecar(
                LocalSidecarRole.Nfo,
                "NFO 内容保持不变",
                localNfoPath,
                targetNfoPath,
                expectations,
                transfers,
                changes,
                overwriteConflicts,
                retirePaths);
        }

        PlanArtwork(LocalSidecarRole.Poster, "poster", saveOptions.DownloadPoster, replacePoster,
            localPosterPath, targetPosterPath, expectations, transfers, changes, overwriteConflicts, retirePaths);
        PlanArtwork(LocalSidecarRole.Fanart, "fanart", saveOptions.DownloadFanart, replaceFanart,
            localFanartPath, targetFanartPath, expectations, transfers, changes, overwriteConflicts, retirePaths);
        if (!generateExtrafanart && !sharedStills)
        {
            foreach (var localPath in localExtrafanartPaths)
            {
                var targetPath = Path.Combine(targetDirectory, "extrafanart", Path.GetFileName(localPath));
                AddPreservedSidecar(
                    LocalSidecarRole.Extrafanart,
                    "本地 extrafanart 内容保持不变",
                    localPath,
                    targetPath,
                    expectations,
                    transfers,
                    changes,
                    overwriteConflicts,
                    retirePaths);
            }

        }

        var explicitlyPlanned = new HashSet<string>(
            new[] { targetNfoPath, targetPosterPath, targetFanartPath }
                .Where(path => path is not null)
                .Select(path => Path.GetFullPath(path!)),
            FileSystemPathSemantics.PathComparer);
        var expectedOutputPaths = OutputService.GetExpectedOutputFiles(
                outputAnchorPath,
            metadata,
            outputOptions,
            outputNamingMode,
            OutputService.SelectScreenshotLocations(extrafanartSourceLocations ?? metadata.ScreenshotUrls).Count,
            outputFileNames)
            .ToArray();
        foreach (var outputPath in expectedOutputPaths)
        {
            if (explicitlyPlanned.Contains(Path.GetFullPath(outputPath)))
            {
                continue;
            }

            var exists = File.Exists(outputPath);
            changes.Add(new PlannedFileChange(
                exists ? PlannedChangeKind.ReplaceImage : PlannedChangeKind.CreateFile,
                exists ? "替换剧照" : "生成剧照",
                outputPath,
                null,
                exists));
            AddOverwriteConflict(outputPath, exists, overwriteConflicts);
        }

        if (generateExtrafanart && !sharedStills)
        {
            var outputs = expectedOutputPaths.ToHashSet(FileSystemPathSemantics.PathComparer);
            foreach (var localPath in localExtrafanartPaths)
            {
                retirePaths.Add(localPath);
                if (outputs.Contains(localPath))
                {
                    continue;
                }

                changes.Add(new PlannedFileChange(
                    PlannedChangeKind.RemoveFile,
                    "移除未选或迁移后的本地剧照",
                    localPath));
            }
        }

        var nfoContext = outputOptions.WriteNfo
            ? new NfoWriteContext(localBundle, updatePosterReference, posterReference, updateFanartReference, fanartReference)
            : null;
        var crossVolume = videoTransfers.Any(transfer => transfer.WillMove && transfer.RequiresVerifiedCopy);
        var plan = new SavePlan(
            sourceVideoPath,
            targetVideoPath,
            targetDirectory,
            targetBaseName,
            saveOptions,
            effectiveOrganizationOptions,
            changes,
            overwriteConflicts.Distinct(FileSystemPathSemantics.PathComparer).ToArray(),
            blockingConflicts.Distinct(StringComparer.Ordinal).ToArray())
        {
            ReviewedMetadata = metadata,
            OutputGenerationOptions = outputOptions,
            OutputAnchorPath = outputAnchorPath,
            OutputNamingMode = outputNamingMode,
            OutputFileNames = outputFileNames,
            VideoTransfers = videoTransfers,
            LocalContext = localContext,
            NfoWriteContext = nfoContext,
            SidecarTransfers = transfers.ToArray(),
            SourceFileExpectations = expectations.Values.ToArray(),
            PreviewTargetExpectations = CaptureOutputTargets(expectedOutputPaths, transfers, expectations, overwriteConflicts, cancellationToken),
            SourcePathsToRetire = retirePaths.Distinct(FileSystemPathSemantics.PathComparer).ToArray(),
            ExtrafanartSourceLocations = extrafanartSourceLocations,
            RequiresVerifiedVideoCopy = crossVolume,
            CrossVolumeVideoBytes = crossVolume
                ? videoTransfers.Where(transfer => transfer.WillMove).Sum(transfer => transfer.PreviewSource!.Length)
                : 0
        };
        return SharedStillConflict(plan) is { } conflict
            ? plan with { BlockingConflicts = [.. plan.BlockingConflicts, conflict] }
            : plan;
    }

    public async Task<OrganizedSaveResult> ExecuteAsync(
        SavePlan plan,
        MovieMetadata metadata,
        bool allowOverwrite,
        CancellationToken cancellationToken = default,
        IProgress<FileTransactionProgress>? progress = null)
    {
        // Execution can outlive the current selection and the editor that created the plan.
        metadata = plan.ReviewedMetadata ?? metadata.Copy();
        ValidatePlanPathSafety(plan);
        if (plan.VideoTransfers.Count > 1)
        {
            return await ExecuteMultipartAsync(
                plan,
                metadata,
                allowOverwrite,
                cancellationToken,
                progress);
        }

        progress?.Report(new FileTransactionProgress(
            FileTransactionStage.Preparing,
            "正在准备 metadata 与安全事务…"));
        if (plan.HasBlockingConflicts)
        {
            throw new IOException(string.Join(Environment.NewLine, plan.BlockingConflicts));
        }
        if (!File.Exists(plan.SourceVideoPath))
        {
            throw new FileNotFoundException("执行前找不到原影片，未进行任何更改。", plan.SourceVideoPath);
        }
        plan.VideoTransfers.Single().VerifySource();
        await ValidatePreviewFilesAsync(plan, cancellationToken);
        if (plan.VideoWillMove && (File.Exists(plan.TargetVideoPath) || Directory.Exists(plan.TargetVideoPath)))
        {
            throw new IOException($"目标影片已经存在，未进行任何更改：{plan.TargetVideoPath}");
        }

        var currentConflicts = GetPlannedWritePaths(plan, metadata).Where(File.Exists).ToArray();
        if (currentConflicts.Length > 0 && !allowOverwrite)
        {
            throw new IOException(
                $"以下 metadata 文件已经存在：{Environment.NewLine}{string.Join(Environment.NewLine, currentConflicts)}");
        }

        var sourceDirectory = Path.GetDirectoryName(plan.SourceVideoPath)!;
        var sourceCleanupRoot = TemporaryDirectoryCleanup.ExistingRoot.Capture(sourceDirectory);
        var targetCleanupRoot = TemporaryDirectoryCleanup.ExistingRoot.Capture(Directory.Exists(plan.TargetDirectory)
            ? plan.TargetDirectory : plan.OrganizationOptions.UsesCustomRoot
                ? CustomRootHistory.NormalizePath(plan.OrganizationOptions.CustomRootDirectory) : sourceDirectory);
        var operationId = Guid.NewGuid().ToString("N");
        var sourceStagingRoot = Path.Combine(sourceDirectory, $".JavMetaLite-{operationId}.tmp");
        var stagingVideoPath = Path.Combine(
            sourceStagingRoot,
            plan.TargetBaseName + Path.GetExtension(plan.TargetVideoPath));
        var crossVolumeCopy = plan.RequiresVerifiedVideoCopy && plan.VideoWillMove;
        var fullVerification = crossVolumeCopy &&
                               plan.OrganizationOptions.CrossVolumeVerification is
                                   CrossVolumeVerificationMode.FullSha256;
        var targetStagingRoot = crossVolumeCopy || !PathsEqual(sourceDirectory, plan.TargetDirectory)
            ? Path.Combine(plan.TargetDirectory, $".JavMetaLite-target-{operationId}.tmp")
            : sourceStagingRoot;
        var sourceRetireRoot = Path.Combine(sourceStagingRoot, "retired");
        var committedOutputs = new List<TransactionFileOwnership>();
        var backups = new List<(string BackupPath, string OriginalPath)>();
        var createdDirectories = new CreatedOutputDirectories();
        var sourceVideoRetired = false;
        string? sourceVideoBackupPath = null;
        using var copies = new CopiedVideoSet();
        TransactionFileOwnership? committedVideo = null;
        var operationSucceeded = false;
        var rollbackSucceeded = false;
        OrganizedSaveResult? completedResult = null;
        Exception? operationError = null;
        using var timing = new SaveTimingLog("transaction", metadata.Id);
        timing.Begin("metadataPrepare");

        if (crossVolumeCopy)
        {
            EnsureTargetCapacity(plan.SourceVideoPath, plan.TargetDirectory);
        }

        AppLog.Info(
            $"开始执行保存计划 source={plan.SourceVideoPath} target={plan.TargetVideoPath} " +
            $"organize={plan.OrganizationOptions.CreateMovieFolder} rename={plan.OrganizationOptions.RenameVideo} " +
            $"roundTrip={plan.NfoWriteContext?.LocalBundle is not null} transfers={plan.SidecarTransfers.Count} " +
            $"crossVolumeCopy={crossVolumeCopy} verification={plan.OrganizationOptions.CrossVolumeVerification}");

        try
        {
            progress?.Report(new FileTransactionProgress(FileTransactionStage.Preparing,
                "Preparing transaction staging directory", TemporaryPath: sourceStagingRoot));
            Directory.CreateDirectory(sourceStagingRoot);
            var stagedResult = HasOutputs(plan.OutputGenerationOptions)
                ? await _outputService.SaveAsync(
                    plan.SourceVideoPath,
                    stagingVideoPath,
                    metadata,
                    plan.OutputGenerationOptions with { OverwriteExisting = true },
                    plan.NfoWriteContext,
                    plan.OutputNamingMode,
                    cancellationToken,
                    plan.ExtrafanartSourceLocations,
                    plan.OutputFileNames)
                : new SaveResult(null, null, null, [], false);

            timing.Begin("stageAndVerify");
            var mappings = await StageSidecarsAsync(plan, stagedResult, sourceStagingRoot, cancellationToken);

            if (!Directory.Exists(plan.TargetDirectory))
            {
                ValidateTargetRootAvailability(plan);
                createdDirectories.Ensure(plan.TargetDirectory);
            }

            if (!crossVolumeCopy && !PathsEqual(sourceStagingRoot, targetStagingRoot))
                progress?.Report(new FileTransactionProgress(FileTransactionStage.Preparing,
                    "Preparing target transaction recovery directory", TemporaryPath: targetStagingRoot));

            string? targetStagedVideoPath = null;
            if (crossVolumeCopy)
            {
                progress?.Report(new FileTransactionProgress(FileTransactionStage.Preparing,
                    "Preparing verified-copy target staging directory", TemporaryPath: targetStagingRoot));
                mappings = CopyStagedSidecars(mappings, sourceStagingRoot,
                    Path.Combine(targetStagingRoot, "payload"), cancellationToken);

                targetStagedVideoPath = Path.Combine(
                    targetStagingRoot,
                    "movie",
                    Path.GetFileName(plan.TargetVideoPath));
                copies.RecordSource(await StageVideoAsync(plan.VideoTransfers.Single(), targetStagedVideoPath,
                    fullVerification, progress, cancellationToken));
            }

            if (plan.VideoWillMove && (File.Exists(plan.TargetVideoPath) || Directory.Exists(plan.TargetVideoPath)))
            {
                throw new IOException($"目标影片在预览后被占用：{plan.TargetVideoPath}");
            }
            var lateConflicts = mappings.Select(item => item.FinalPath).Where(File.Exists).ToArray();
            if (lateConflicts.Length > 0 && !allowOverwrite)
            {
                throw new IOException(
                    $"metadata 文件在预览后出现冲突：{Environment.NewLine}{string.Join(Environment.NewLine, lateConflicts)}");
            }

            timing.Begin("commit");
            progress?.Report(new FileTransactionProgress(
                FileTransactionStage.Committing,
                "正在提交目标影片与 metadata…"));
            ValidateSourceExpectations(plan.SourceFileExpectations, cancellationToken);
            await CommitSidecarsAsync(plan, mappings, allowOverwrite, targetStagingRoot, backups,
                committedOutputs, createdDirectories, cancellationToken);

            if (crossVolumeCopy)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ownership = await FileSharingRetry.RunAsync(() => TransactionFileOwnership.Capture(
                    targetStagedVideoPath!, plan.TargetVideoPath, targetStagingRoot, copies.HashOf(plan.SourceVideoPath)),
                    "capture-ownership", targetStagedVideoPath!, cancellationToken);
                await ownership.MoveAsync(targetStagedVideoPath!, plan.TargetVideoPath,
                    () => committedVideo = ownership, cancellationToken);
                copies.RecordTarget(plan.SourceVideoPath, ownership);
            }

            await RetireSidecarsAsync(plan, committedOutputs, sourceRetireRoot, backups, cancellationToken);

            if (plan.VideoWillMove)
            {
                if (crossVolumeCopy)
                {
                    progress?.Report(new FileTransactionProgress(
                        fullVerification
                            ? FileTransactionStage.RetiringSource
                            : FileTransactionStage.RetiringSourceFast,
                        fullVerification
                            ? "目标校验与提交完成，正在移除来源影片…"
                            : "目标复制与提交完成，正在移除来源影片…"));
                    sourceVideoBackupPath = Path.Combine(
                        sourceRetireRoot,
                        "movie",
                        Path.GetFileName(plan.SourceVideoPath));
                    Directory.CreateDirectory(Path.GetDirectoryName(sourceVideoBackupPath)!);
                    await copies.CheckBeforeRetirementAsync(progress, cancellationToken);
                    await FileSharingRetry.MoveAsync(plan.SourceVideoPath, sourceVideoBackupPath, cancellationToken);
                    sourceVideoRetired = true;
                    copies.RecordRetirement(plan.SourceVideoPath, sourceVideoBackupPath);
                }
                else
                {
                    var ownership = await FileSharingRetry.RunAsync(() => TransactionFileOwnership.Capture(
                        plan.SourceVideoPath, plan.TargetVideoPath, targetStagingRoot,
                        previewSource: plan.VideoTransfers.Single().PreviewSource),
                        "capture-ownership", plan.SourceVideoPath, cancellationToken);
                    await ownership.MoveAsync(plan.SourceVideoPath, plan.TargetVideoPath,
                        () => committedVideo = ownership, cancellationToken);
                }
            }

            var videoMoved = committedVideo is not null;
            var finalResult = new SaveResult(
                ResolveFinalPath(stagedResult.NfoPath, sourceStagingRoot, plan.TargetDirectory),
                ResolveFinalPath(stagedResult.PosterPath, sourceStagingRoot, plan.TargetDirectory),
                ResolveFinalPath(stagedResult.FanartPath, sourceStagingRoot, plan.TargetDirectory),
                stagedResult.ExtrafanartPaths
                    .Select(path => ResolveFinalPath(path, sourceStagingRoot, plan.TargetDirectory)!)
                    .ToArray(),
                stagedResult.FanartUsedFullCover);
            AppLog.Info($"保存计划完成 video={plan.TargetVideoPath} outputs={committedOutputs.Count} moved={videoMoved}");
            progress?.Report(new FileTransactionProgress(
                FileTransactionStage.Completed,
                crossVolumeCopy
                    ? fullVerification
                        ? "安全复制、校验与提交已完成"
                        : "快速跨卷复制与提交已完成"
                    : "安全保存已完成"));
            CheckSidecarsBeforeCleanup(plan, committedOutputs, backups.Count > 0, cancellationToken);
            copies.CheckBeforeCleanup();
            operationSucceeded = true;
            rollbackSucceeded = true;
            timing.Complete();
            return completedResult = new OrganizedSaveResult(finalResult, plan.TargetVideoPath, videoMoved)
            {
                CommittedFiles = committedOutputs.Append(committedVideo).OfType<TransactionFileOwnership>()
                    .Select(file => file.Fingerprint).OfType<CommittedFileFingerprint>().ToArray()
            };
        }
        catch (Exception exception)
        {
            timing.Begin("rollback");
            operationError = exception;
            AppLog.Error("保存计划失败，开始恢复文件", exception);
            copies.Dispose();
            var rollbackErrors = await RollbackAsync(
                plan,
                crossVolumeCopy,
                sourceVideoRetired,
                sourceVideoBackupPath,
                committedVideo,
                committedOutputs,
                backups);
            rollbackSucceeded = rollbackErrors.Count == 0;
            if (!rollbackSucceeded)
            {
                var recoveryPaths = !PathsEqual(sourceStagingRoot, targetStagingRoot)
                    ? $"{sourceStagingRoot}；{targetStagingRoot}"
                    : sourceStagingRoot;
                AppLog.Error($"文件恢复不完整，临时备份保留在 {recoveryPaths}", new AggregateException(rollbackErrors));
                throw new FileRecoveryException(
                    $"保存失败且自动恢复不完整。请保留现场并检查：{recoveryPaths}",
                    new[] { sourceStagingRoot, targetStagingRoot }.Distinct(FileSystemPathSemantics.PathComparer).ToArray(),
                    new AggregateException(new[] { exception }.Concat(rollbackErrors)));
            }
            AppLog.Info("文件恢复完成，原影片和 sidecar 保持不变");
            throw;
        }
        finally
        {
            timing.Begin("cleanup");
            if (operationSucceeded)
                TryRemoveMigratedExtrafanartDirectory(plan);
            if (rollbackSucceeded)
            {
                var cleanupIssues = new List<TemporaryCleanupIssue>();
                foreach (var path in new[] { sourceStagingRoot, targetStagingRoot }.Distinct(FileSystemPathSemantics.PathComparer))
                    if (await TemporaryDirectoryCleanup.TryDeleteUnderRootAsync(path,
                            FileSystemPathSemantics.PathComparer.Equals(path, sourceStagingRoot) ? sourceCleanupRoot : targetCleanupRoot,
                            _cleanupDirectory) is { } issue) cleanupIssues.Add(issue);
                if (completedResult is not null) completedResult.CleanupIssues = cleanupIssues;
                if (cleanupIssues.Count > 0 && !operationSucceeded)
                    throw new TemporaryCleanupException(cleanupIssues, operationError);
                if (cleanupIssues.Count == 0)
                    AppLog.Info("本次事务临时目录清理已确认完成");
                if (!operationSucceeded) createdDirectories.Rollback();
            }
        }
    }

    private async Task<OrganizedSaveResult> ExecuteMultipartAsync(
        SavePlan plan,
        MovieMetadata metadata,
        bool allowOverwrite,
        CancellationToken cancellationToken,
        IProgress<FileTransactionProgress>? progress)
    {
        progress?.Report(new FileTransactionProgress(
            FileTransactionStage.Preparing,
            "正在准备多分段影片与 metadata 安全事务…"));
        if (plan.HasBlockingConflicts)
        {
            throw new IOException(string.Join(Environment.NewLine, plan.BlockingConflicts));
        }

        foreach (var transfer in plan.VideoTransfers)
        {
            if (!File.Exists(transfer.SourcePath))
            {
                throw new FileNotFoundException("执行前找不到原影片分段，未进行任何更改。", transfer.SourcePath);
            }
            transfer.VerifySource();
            if (transfer.WillMove && (File.Exists(transfer.TargetPath) || Directory.Exists(transfer.TargetPath)))
            {
                throw new IOException($"目标影片分段已经存在，未进行任何更改：{transfer.TargetPath}");
            }
        }

        await ValidatePreviewFilesAsync(plan, cancellationToken);
        var currentConflicts = GetPlannedWritePaths(plan, metadata).Where(File.Exists).ToArray();
        if (currentConflicts.Length > 0 && !allowOverwrite)
        {
            throw new IOException(
                $"以下 metadata 文件已经存在：{Environment.NewLine}{string.Join(Environment.NewLine, currentConflicts)}");
        }

        var sourceDirectory = Path.GetDirectoryName(plan.SourceVideoPath)!;
        var sourceCleanupRoot = TemporaryDirectoryCleanup.ExistingRoot.Capture(sourceDirectory);
        var targetCleanupRoot = TemporaryDirectoryCleanup.ExistingRoot.Capture(Directory.Exists(plan.TargetDirectory)
            ? plan.TargetDirectory : plan.OrganizationOptions.UsesCustomRoot
                ? CustomRootHistory.NormalizePath(plan.OrganizationOptions.CustomRootDirectory) : sourceDirectory);
        var operationId = Guid.NewGuid().ToString("N");
        var sourceStagingRoot = Path.Combine(sourceDirectory, $".JavMetaLite-{operationId}.tmp");
        var stagingOutputAnchorPath = Path.Combine(
            sourceStagingRoot,
            plan.TargetBaseName + Path.GetExtension(plan.OutputAnchorPath));
        var crossVolumeCopy = plan.RequiresVerifiedVideoCopy || plan.VideoTransfers.Any(transfer =>
            transfer.WillMove && transfer.RequiresVerifiedCopy);
        var fullVerification = crossVolumeCopy &&
                               plan.OrganizationOptions.CrossVolumeVerification is
                                   CrossVolumeVerificationMode.FullSha256;
        var targetStagingRoot = crossVolumeCopy || !PathsEqual(sourceDirectory, plan.TargetDirectory)
            ? Path.Combine(plan.TargetDirectory, $".JavMetaLite-target-{operationId}.tmp")
            : sourceStagingRoot;
        var sourceRetireRoot = Path.Combine(sourceStagingRoot, "retired");
        var committedOutputs = new List<TransactionFileOwnership>();
        var backups = new List<(string BackupPath, string OriginalPath)>();
        var committedVideoTargets = new List<TransactionFileOwnership>();
        using var copies = new CopiedVideoSet();
        var retiredVideoSources = new List<(string BackupPath, string OriginalPath)>();
        var sameVolumeMoves = new List<(VideoFileTransfer Transfer, TransactionFileOwnership Ownership)>();
        var createdDirectories = new CreatedOutputDirectories();
        var operationSucceeded = false;
        var rollbackSucceeded = false;
        using var timing = new SaveTimingLog("transaction-multipart", metadata.Id);
        OrganizedSaveResult? completedResult = null;
        Exception? operationError = null;
        timing.Begin("metadataPrepare");

        if (crossVolumeCopy)
        {
            EnsureTargetCapacity(
                plan.VideoTransfers.Where(transfer => transfer.WillMove).Select(transfer => transfer.SourcePath),
                plan.TargetDirectory);
        }

        AppLog.Info(
            $"开始执行多分段保存计划 parts={plan.VideoTransfers.Count} source={plan.SourceVideoPath} " +
            $"target={plan.TargetDirectory} roundTrip={plan.NfoWriteContext?.LocalBundle is not null} " +
            $"crossVolumeCopy={crossVolumeCopy} verification={plan.OrganizationOptions.CrossVolumeVerification}");

        try
        {
            progress?.Report(new FileTransactionProgress(FileTransactionStage.Preparing,
                "Preparing transaction staging directory", TemporaryPath: sourceStagingRoot));
            Directory.CreateDirectory(sourceStagingRoot);
            var stagedResult = HasOutputs(plan.OutputGenerationOptions)
                ? await _outputService.SaveAsync(
                    plan.SourceVideoPath,
                    stagingOutputAnchorPath,
                    metadata,
                    plan.OutputGenerationOptions with { OverwriteExisting = true },
                    plan.NfoWriteContext,
                    plan.OutputNamingMode,
                    cancellationToken,
                    plan.ExtrafanartSourceLocations,
                    plan.OutputFileNames)
                : new SaveResult(null, null, null, [], false);

            timing.Begin("stageAndVerify");
            var mappings = await StageSidecarsAsync(plan, stagedResult, sourceStagingRoot, cancellationToken);

            if (!Directory.Exists(plan.TargetDirectory))
            {
                ValidateTargetRootAvailability(plan);
                createdDirectories.Ensure(plan.TargetDirectory);
            }

            if (!crossVolumeCopy && !PathsEqual(sourceStagingRoot, targetStagingRoot))
                progress?.Report(new FileTransactionProgress(FileTransactionStage.Preparing,
                    "Preparing target transaction recovery directory", TemporaryPath: targetStagingRoot));

            var stagedVideos = new List<(VideoFileTransfer Transfer, string StagedPath)>();
            if (crossVolumeCopy)
            {
                progress?.Report(new FileTransactionProgress(FileTransactionStage.Preparing,
                    "Preparing verified-copy target staging directory", TemporaryPath: targetStagingRoot));
                mappings = CopyStagedSidecars(mappings, sourceStagingRoot,
                    Path.Combine(targetStagingRoot, "payload"), cancellationToken);

                var movingTransfers = plan.VideoTransfers.Where(transfer => transfer.WillMove).ToArray();
                for (var index = 0; index < movingTransfers.Length; index++)
                {
                    var transfer = movingTransfers[index];
                    var stagedVideoPath = Path.Combine(
                        targetStagingRoot,
                        "movie",
                        $"{index:D2}-{Path.GetFileName(transfer.TargetPath)}");
                    copies.RecordSource(await StageVideoAsync(transfer, stagedVideoPath,
                        fullVerification, progress, cancellationToken));
                    stagedVideos.Add((transfer, stagedVideoPath));
                }
            }

            var lateVideoConflicts = plan.VideoTransfers
                .Where(transfer => transfer.WillMove)
                .Select(transfer => transfer.TargetPath)
                .Where(path => File.Exists(path) || Directory.Exists(path))
                .ToArray();
            if (lateVideoConflicts.Length > 0)
            {
                throw new IOException(
                    $"目标影片分段在预览后被占用：{Environment.NewLine}{string.Join(Environment.NewLine, lateVideoConflicts)}");
            }
            var lateConflicts = mappings.Select(item => item.FinalPath).Where(File.Exists).ToArray();
            if (lateConflicts.Length > 0 && !allowOverwrite)
            {
                throw new IOException(
                    $"metadata 文件在预览后出现冲突：{Environment.NewLine}{string.Join(Environment.NewLine, lateConflicts)}");
            }

            timing.Begin("commit");
            progress?.Report(new FileTransactionProgress(
                FileTransactionStage.Committing,
                "正在提交多分段影片与 metadata…"));
            ValidateSourceExpectations(plan.SourceFileExpectations, cancellationToken);
            await CommitSidecarsAsync(plan, mappings, allowOverwrite, targetStagingRoot, backups,
                committedOutputs, createdDirectories, cancellationToken);

            foreach (var stagedVideo in stagedVideos)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ownership = await FileSharingRetry.RunAsync(() => TransactionFileOwnership.Capture(
                    stagedVideo.StagedPath, stagedVideo.Transfer.TargetPath, targetStagingRoot,
                    copies.HashOf(stagedVideo.Transfer.SourcePath)),
                    "capture-ownership", stagedVideo.StagedPath, cancellationToken);
                await ownership.MoveAsync(stagedVideo.StagedPath, stagedVideo.Transfer.TargetPath,
                    () => committedVideoTargets.Add(ownership), cancellationToken);
                copies.RecordTarget(stagedVideo.Transfer.SourcePath, ownership);
            }

            await RetireSidecarsAsync(plan, committedOutputs, sourceRetireRoot, backups, cancellationToken);

            var movingVideoTransfers = plan.VideoTransfers.Where(transfer => transfer.WillMove).ToArray();
            if (crossVolumeCopy)
            {
                progress?.Report(new FileTransactionProgress(
                    fullVerification ? FileTransactionStage.RetiringSource : FileTransactionStage.RetiringSourceFast,
                    fullVerification
                        ? "所有分段校验与提交完成，正在移除来源影片…"
                        : "所有分段复制与提交完成，正在移除来源影片…"));
                await copies.CheckBeforeRetirementAsync(progress, cancellationToken);
                for (var index = 0; index < movingVideoTransfers.Length; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var transfer = movingVideoTransfers[index];
                    var backupPath = Path.Combine(
                        sourceRetireRoot,
                        "movie",
                        $"{index:D2}-{Path.GetFileName(transfer.SourcePath)}");
                    Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                    await FileSharingRetry.MoveAsync(transfer.SourcePath, backupPath, cancellationToken);
                    retiredVideoSources.Add((backupPath, transfer.SourcePath));
                    copies.RecordRetirement(transfer.SourcePath, backupPath);
                }
            }
            else
            {
                foreach (var transfer in movingVideoTransfers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var ownership = await FileSharingRetry.RunAsync(() => TransactionFileOwnership.Capture(
                        transfer.SourcePath, transfer.TargetPath, targetStagingRoot, previewSource: transfer.PreviewSource),
                        "capture-ownership", transfer.SourcePath, cancellationToken);
                    await ownership.MoveAsync(transfer.SourcePath, transfer.TargetPath,
                        () => sameVolumeMoves.Add((transfer, ownership)), cancellationToken);
                }
            }

            var finalResult = new SaveResult(
                ResolveFinalPath(stagedResult.NfoPath, sourceStagingRoot, plan.TargetDirectory),
                ResolveFinalPath(stagedResult.PosterPath, sourceStagingRoot, plan.TargetDirectory),
                ResolveFinalPath(stagedResult.FanartPath, sourceStagingRoot, plan.TargetDirectory),
                stagedResult.ExtrafanartPaths
                    .Select(path => ResolveFinalPath(path, sourceStagingRoot, plan.TargetDirectory)!)
                    .ToArray(),
                stagedResult.FanartUsedFullCover);
            var targetVideoPaths = plan.VideoTransfers.Select(transfer => transfer.TargetPath).ToArray();
            AppLog.Info(
                $"多分段保存计划完成 parts={targetVideoPaths.Length} outputs={committedOutputs.Count} " +
                $"moved={movingVideoTransfers.Length > 0}");
            progress?.Report(new FileTransactionProgress(
                FileTransactionStage.Completed,
                "多分段影片与共用 metadata 已安全保存"));
            CheckSidecarsBeforeCleanup(plan, committedOutputs, backups.Count > 0, cancellationToken);
            copies.CheckBeforeCleanup();
            operationSucceeded = true;
            rollbackSucceeded = true;
            timing.Complete();
            return completedResult = new OrganizedSaveResult(finalResult, targetVideoPaths[0], movingVideoTransfers.Length > 0)
            {
                VideoPaths = targetVideoPaths,
                CommittedFiles = committedOutputs.Concat(committedVideoTargets).Concat(sameVolumeMoves.Select(move => move.Ownership))
                    .Select(file => file.Fingerprint).OfType<CommittedFileFingerprint>().ToArray()
            };
        }
        catch (Exception exception)
        {
            timing.Begin("rollback");
            AppLog.Error("多分段保存计划失败，开始恢复文件", exception);
            copies.Dispose();
            operationError = exception;
            var rollbackErrors = new List<Exception>();
            foreach (var moved in sameVolumeMoves.AsEnumerable().Reverse())
            {
                await TryRollbackAsync(() => moved.Ownership.RestoreAsync(moved.Transfer.SourcePath, _afterRollbackQuarantine), rollbackErrors);
            }
            foreach (var retired in retiredVideoSources.AsEnumerable().Reverse())
            {
                await TryRollbackAsync(() => FileSharingRetry.MoveAsync(retired.BackupPath, retired.OriginalPath), rollbackErrors);
            }
            foreach (var target in committedVideoTargets.AsEnumerable().Reverse())
            {
                var matchingSource = plan.VideoTransfers.First(transfer =>
                    PathsEqual(transfer.TargetPath, target.Path)).SourcePath;
                await TryRollbackAsync(() => target.RetireAsync(matchingSource, _afterRollbackQuarantine), rollbackErrors);
            }
            foreach (var output in committedOutputs.AsEnumerable().Reverse())
            {
                await TryRollbackAsync(() => output.RetireAsync(null, _afterRollbackQuarantine), rollbackErrors);
            }
            foreach (var backup in backups.AsEnumerable().Reverse())
            {
                await TryRollbackAsync(async () =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(backup.OriginalPath)!);
                    await FileSharingRetry.MoveAsync(backup.BackupPath, backup.OriginalPath);
                }, rollbackErrors);
            }

            foreach (var retired in committedOutputs.Concat(committedVideoTargets))
                await TryRollbackAsync(retired.VerifyRetiredBeforeCleanupAsync, rollbackErrors);

            rollbackSucceeded = rollbackErrors.Count == 0;
            if (!rollbackSucceeded)
            {
                var recoveryPaths = !PathsEqual(sourceStagingRoot, targetStagingRoot)
                    ? $"{sourceStagingRoot}；{targetStagingRoot}"
                    : sourceStagingRoot;
                throw new FileRecoveryException(
                    $"多分段保存失败且自动恢复不完整。请保留现场并检查：{recoveryPaths}",
                    new[] { sourceStagingRoot, targetStagingRoot }.Distinct(FileSystemPathSemantics.PathComparer).ToArray(),
                    new AggregateException(new[] { exception }.Concat(rollbackErrors)));
            }
            AppLog.Info("多分段文件恢复完成，原影片和 sidecar 保持不变");
            throw;
        }
        finally
        {
            timing.Begin("cleanup");
            if (operationSucceeded)
                TryRemoveMigratedExtrafanartDirectory(plan);
            if (rollbackSucceeded)
            {
                var cleanupIssues = new List<TemporaryCleanupIssue>();
                foreach (var path in new[] { sourceStagingRoot, targetStagingRoot }.Distinct(FileSystemPathSemantics.PathComparer))
                    if (await TemporaryDirectoryCleanup.TryDeleteUnderRootAsync(path,
                            FileSystemPathSemantics.PathComparer.Equals(path, sourceStagingRoot) ? sourceCleanupRoot : targetCleanupRoot,
                            _cleanupDirectory) is { } issue) cleanupIssues.Add(issue);
                if (completedResult is not null) completedResult.CleanupIssues = cleanupIssues;
                if (cleanupIssues.Count > 0 && !operationSucceeded)
                    throw new TemporaryCleanupException(cleanupIssues, operationError);
                if (cleanupIssues.Count == 0)
                    AppLog.Info("本次事务临时目录清理已确认完成");
                if (!operationSucceeded) createdDirectories.Rollback();
            }
        }
    }

    private static void TryRemoveMigratedExtrafanartDirectory(SavePlan plan)
    {
        var sourceDirectory = Path.GetDirectoryName(plan.SourceVideoPath)!;
        if (PathsEqual(sourceDirectory, plan.TargetDirectory)) return;
        var directory = Path.Combine(sourceDirectory, "extrafanart");
        // Only clean the directory involved in this successful transaction, never its parent.
        if (!plan.SourcePathsToRetire.Any(path => PathsEqual(Path.GetDirectoryName(path)!, directory))) return;
        try
        {
            if (!Directory.Exists(directory) ||
                (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(sourceDirectory) & FileAttributes.ReparsePoint) != 0 ||
                Directory.EnumerateFileSystemEntries(directory).Any()) return;
            // A concurrent new entry makes this fail safely; never recursively delete.
            Directory.Delete(directory, recursive: false);
            AppLog.Info($"已清理迁移后的空剧照目录：{directory}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Warning($"保存已完成，无法清理空剧照目录：{directory}", exception);
        }
    }

    private static void PlanArtwork(
        LocalSidecarRole role,
        string displayName,
        bool requested,
        bool replace,
        string? localPath,
        string? targetPath,
        IReadOnlyDictionary<string, SourceFileExpectation> expectations,
        ICollection<LocalSidecarTransfer> transfers,
        ICollection<PlannedFileChange> changes,
        ICollection<string> overwriteConflicts,
        ICollection<string> retirePaths)
    {
        if (replace && targetPath is not null)
        {
            var targetExists = File.Exists(targetPath);
            var replacesLocal = localPath is not null;
            changes.Add(new PlannedFileChange(
                targetExists || replacesLocal ? PlannedChangeKind.ReplaceImage : PlannedChangeKind.CreateFile,
                targetExists || replacesLocal ? $"替换 {displayName}" : $"生成 {displayName}",
                targetPath,
                localPath,
                targetExists));
            AddOverwriteConflict(targetPath, targetExists, overwriteConflicts);
            AddRetirePath(localPath, targetPath, retirePaths);
            return;
        }
        if (localPath is not null && targetPath is not null)
        {
            AddPreservedSidecar(role, $"{displayName} 内容保持不变", localPath, targetPath,
                expectations, transfers, changes, overwriteConflicts, retirePaths);
            return;
        }
        if (requested)
        {
            changes.Add(new PlannedFileChange(
                PlannedChangeKind.KeepFile,
                $"本地 {displayName} 缺失，保持缺失",
                targetPath ?? $"{displayName}（无文件）"));
        }
    }

    private static void AddPreservedSidecar(
        LocalSidecarRole role,
        string description,
        string sourcePath,
        string destinationPath,
        IReadOnlyDictionary<string, SourceFileExpectation> expectations,
        ICollection<LocalSidecarTransfer> transfers,
        ICollection<PlannedFileChange> changes,
        ICollection<string> overwriteConflicts,
        ICollection<string> retirePaths)
    {
        var samePath = PathsEqual(sourcePath, destinationPath);
        changes.Add(new PlannedFileChange(
            PlannedChangeKind.KeepFile,
            samePath ? description : $"迁移并保持 {description}",
            destinationPath,
            samePath ? null : sourcePath,
            !samePath && File.Exists(destinationPath)));
        if (samePath)
        {
            return;
        }
        if (!expectations.TryGetValue(sourcePath, out var expectation))
            throw new PreviewFileChangedException(sourcePath, "Missing fingerprint for migrated sidecar");
        transfers.Add(new LocalSidecarTransfer(role, sourcePath, destinationPath, expectation.ExpectedSha256));
        AddOverwriteConflict(destinationPath, File.Exists(destinationPath), overwriteConflicts);
        AddRetirePath(sourcePath, destinationPath, retirePaths);
    }

    private static string? BuildPreservedTarget(
        string? sourcePath,
        string targetDirectory,
        string targetBaseName,
        string suffix,
        OutputNamingMode namingMode,
        string folderBaseName) =>
        sourcePath is null
            ? null
            : Path.Combine(
                targetDirectory,
                (namingMode is OutputNamingMode.MovieFolder
                    ? folderBaseName
                    : targetBaseName + suffix) + Path.GetExtension(sourcePath).ToLowerInvariant());

    private static void AddExpectation(
        string? path,
        string? expectedHash,
        string description,
        Dictionary<string, SourceFileExpectation> expectations,
        ICollection<string> blockingConflicts,
        CancellationToken token)
    {
        if (path is null)
        {
            return;
        }
        if (!File.Exists(path))
        {
            blockingConflicts.Add($"{description} 已不存在，请重新选择影片：{path}");
            return;
        }
        var currentHash = expectations.GetValueOrDefault(path)?.ExpectedSha256 ?? ComputeSha256(path, token);
        if (!string.IsNullOrWhiteSpace(expectedHash) &&
            !string.Equals(currentHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            blockingConflicts.Add($"{description} 在载入后已被外部修改，请重新选择影片：{path}");
        }
        expectations.TryAdd(path, new SourceFileExpectation(path, expectedHash ?? currentHash, description));
    }

    private static void ValidateSourceExpectations(IEnumerable<SourceFileExpectation> expectations, CancellationToken token)
    {
        foreach (var expectation in expectations)
        {
            token.ThrowIfCancellationRequested();
            FileSystemPathSemantics.ValidateCanonicalPath(expectation.Path);
            if (!File.Exists(expectation.Path))
            {
                throw new PreviewFileChangedException(expectation.Path, $"{expectation.Description} 在预览后消失");
            }
            if (!string.Equals(ComputeSha256(expectation.Path, token), expectation.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new PreviewFileChangedException(expectation.Path, $"{expectation.Description} 在预览后发生变化");
            }
        }
    }

    // Retry only the read-only pass. After a lock clears, compare all inputs
    // and targets with the same preview, without repeating any writes.
    private static Task ValidatePreviewFilesAsync(SavePlan plan, CancellationToken token) =>
        FileSharingRetry.RunAsync(() => ValidatePreviewFiles(plan, token), "validate-preview", plan.SourceVideoPath, token);

    private static void ValidatePreviewFiles(SavePlan plan, CancellationToken token)
    {
        // In-place edits can describe the same NFO as an input and an output.
        // Check identical expectations just once within this validation pass.
        ValidateSourceExpectations(plan.SourceFileExpectations, token);
        var verified = plan.SourceFileExpectations.Count > 0 && plan.PreviewTargetExpectations.Count > 0
            ? plan.SourceFileExpectations.ToDictionary(e => e.Path, e => e.ExpectedSha256, FileSystemPathSemantics.PathComparer)
            : null;
        ValidateTargetExpectations(plan.PreviewTargetExpectations, token, verified);
    }

    private static void ValidateTargetExpectations(IEnumerable<TargetFileExpectation> expectations, CancellationToken token,
        IReadOnlyDictionary<string, string>? verified = null)
    {
        foreach (var expectation in expectations)
        {
            token.ThrowIfCancellationRequested();
            FileSystemPathSemantics.ValidateCanonicalPath(expectation.Path);
            FileSystemPathSemantics.ValidateUnambiguousPath(expectation.Path);
            var exists = File.Exists(expectation.Path);
            if (Directory.Exists(expectation.Path) || exists != expectation.Exists ||
                new FileInfo(expectation.Path).LinkTarget is not null)
                throw new PreviewFileChangedException(expectation.Path, "Target occupancy changed after preview");
            if (exists && expectation.ExpectedSha256 is { } hash &&
                !string.Equals(verified?.GetValueOrDefault(expectation.Path), hash, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(ComputeSha256(expectation.Path, token), hash, StringComparison.OrdinalIgnoreCase))
                throw new PreviewFileChangedException(expectation.Path, "Target contents changed after preview");
        }
    }

    private static IReadOnlyList<string> GetPlannedWritePaths(SavePlan plan, MovieMetadata metadata) =>
        OutputService.GetExpectedOutputFiles(
                plan.OutputAnchorPath,
                metadata,
                plan.OutputGenerationOptions,
                plan.OutputNamingMode,
                OutputService.SelectScreenshotLocations(plan.ExtrafanartSourceLocations ?? metadata.ScreenshotUrls).Count,
                plan.OutputFileNames)
            .Concat(plan.SidecarTransfers
                .Where(transfer => !PathsEqual(transfer.SourcePath, transfer.DestinationPath))
                .Select(transfer => transfer.DestinationPath))
            .Distinct(FileSystemPathSemantics.PathComparer)
            .ToArray();

    private static void AddOverwriteConflict(string path, bool exists, ICollection<string> conflicts)
    {
        if (exists)
        {
            conflicts.Add(path);
        }
    }

    private static void AddRetirePath(string? sourcePath, string? destinationPath, ICollection<string> retirePaths)
    {
        if (sourcePath is not null && destinationPath is not null && !PathsEqual(sourcePath, destinationPath))
        {
            retirePaths.Add(sourcePath);
        }
    }

    private static string? NormalizePath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : FileSystemPathSemantics.CanonicalizePath(path);

    private static string ComputeSha256(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        return ComputeSha256(stream, token);
    }

    private static string ComputeSha256(Stream stream, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!token.CanBeCanceled) return Convert.ToHexString(SHA256.HashData(stream));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            int read;
            while ((read = stream.Read(buffer)) > 0)
            {
                token.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void EnsureTargetCapacity(string sourceVideoPath, string targetDirectory)
    {
        EnsureTargetCapacity([sourceVideoPath], targetDirectory);
    }

    private static void EnsureTargetCapacity(IEnumerable<string> sourceVideoPaths, string targetDirectory)
    {
        // Unix path roots do not identify mounts. Until a verified mount query is available,
        // let transactional writes report capacity errors instead of checking the wrong disk.
        if (!OperatingSystem.IsWindows()) return;
        const long metadataReserve = 32L * 1024 * 1024;
        var targetRoot = Path.GetPathRoot(Path.GetFullPath(targetDirectory));
        if (string.IsNullOrWhiteSpace(targetRoot) || targetRoot.StartsWith("\\\\", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            var drive = new DriveInfo(targetRoot);
            if (!drive.IsReady)
            {
                throw new IOException($"目标磁盘当前不可用：{targetRoot}");
            }

            var videoLength = sourceVideoPaths.Aggregate(0L, (total, sourcePath) =>
            {
                var length = new FileInfo(sourcePath).Length;
                return total > long.MaxValue - length ? long.MaxValue : total + length;
            });
            var required = videoLength > long.MaxValue - metadataReserve
                ? long.MaxValue
                : videoLength + metadataReserve;
            if (drive.AvailableFreeSpace < required)
            {
                throw new IOException(
                    $"目标磁盘空间不足。至少需要约 {required / 1024d / 1024d:F0} MB，" +
                    $"当前可用 {drive.AvailableFreeSpace / 1024d / 1024d:F0} MB：{targetRoot}");
            }
        }
        catch (IOException)
        {
            throw;
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLog.Warning($"无法预估目标磁盘空间，将由写入事务继续验证：{targetRoot}", exception);
        }
    }

    private static bool HasOutputs(SaveOptions options) =>
        options.WriteNfo || options.DownloadPoster || options.DownloadFanart || options.DownloadExtrafanart;

    private async Task<List<Exception>> RollbackAsync(
        SavePlan plan,
        bool verifiedCopy,
        bool sourceVideoRetired,
        string? sourceVideoBackupPath,
        TransactionFileOwnership? committedVideo,
        IReadOnlyList<TransactionFileOwnership> committedOutputs,
        IReadOnlyList<(string BackupPath, string OriginalPath)> backups)
    {
        var errors = new List<Exception>();
        if (verifiedCopy)
        {
            if (sourceVideoRetired)
            {
                if (sourceVideoBackupPath is null || !File.Exists(sourceVideoBackupPath))
                {
                    errors.Add(new IOException("无法找到来源影片的事务备份，已保留目标影片。"));
                }
                else
                {
                    await TryRollbackAsync(() => FileSharingRetry.MoveAsync(sourceVideoBackupPath, plan.SourceVideoPath), errors);
                }
            }

            if (committedVideo is not null)
            {
                await TryRollbackAsync(() => committedVideo.RetireAsync(plan.SourceVideoPath, _afterRollbackQuarantine), errors);
            }
        }
        else if (committedVideo is not null)
        {
            await TryRollbackAsync(() => committedVideo.RestoreAsync(plan.SourceVideoPath, _afterRollbackQuarantine), errors);
        }
        foreach (var output in committedOutputs.AsEnumerable().Reverse())
        {
            await TryRollbackAsync(() => output.RetireAsync(null, _afterRollbackQuarantine), errors);
        }
        foreach (var backup in backups.Reverse())
        {
            await TryRollbackAsync(async () =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup.OriginalPath)!);
                await FileSharingRetry.MoveAsync(backup.BackupPath, backup.OriginalPath);
            }, errors);
        }
        foreach (var retired in committedOutputs.Append(committedVideo).OfType<TransactionFileOwnership>())
            await TryRollbackAsync(retired.VerifyRetiredBeforeCleanupAsync, errors);
        return errors;
    }

    // Recovery deliberately does not inherit the canceled foreground-operation token.
    private static async Task TryRollbackAsync(Func<Task> action, ICollection<Exception> errors)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            errors.Add(exception);
        }
    }

    private static string? ResolveFinalPath(string? stagedPath, string stagingRoot, string targetDirectory) =>
        stagedPath is null ? null : Path.Combine(targetDirectory, Path.GetRelativePath(stagingRoot, stagedPath));

    private static void ValidateOutputs(SaveOptions options)
    {
        if (!HasOutputs(options))
        {
            throw new InvalidOperationException("请至少选择一种输出：NFO、海报、fanart 或全部剧照。 ");
        }
    }

    private static bool PathsEqual(string left, string right) => FileSystemPathSemantics.PathsEqual(left, right);

    private static void ValidatePlanPathSafety(SavePlan plan)
    {
        ValidateTargetRootAvailability(plan);
        foreach (var path in plan.Changes.SelectMany(change => new[] { change.SourcePath, change.DestinationPath })
                     .Concat(plan.SourceFileExpectations.Select(item => (string?)item.Path))
                     .Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(FileSystemPathSemantics.PathComparer))
        {
            FileSystemPathSemantics.ValidateCanonicalPath(path!);
            FileSystemPathSemantics.ValidateUnambiguousPath(path!);
        }
        FileSystemPathSemantics.ValidateCanonicalPath(plan.SourceVideoPath);
        FileSystemPathSemantics.ValidateCanonicalPath(plan.TargetDirectory);
        if (!OperatingSystem.IsWindows() && plan.VideoWillMove &&
            (!plan.RequiresVerifiedVideoCopy || plan.OrganizationOptions.CrossVolumeVerification != CrossVolumeVerificationMode.FullSha256))
            throw new IOException("Portable video transfers require full SHA-256 verified copy.");
    }

    private static void ValidateTargetRootAvailability(SavePlan plan)
    {
        if (!plan.OrganizationOptions.UsesCustomRoot) return;
        var root = CustomRootHistory.NormalizePath(plan.OrganizationOptions.CustomRootDirectory);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"The selected destination root is no longer available; it will not be recreated: {root}");
        FileSystemPathSemantics.ValidateExistingContainer(root);
    }
}
