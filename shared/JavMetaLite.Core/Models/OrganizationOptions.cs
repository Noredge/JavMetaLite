namespace JavMetaLite.Core.Models;

public enum OrganizationTargetMode
{
    VideoDirectory,
    SourceNumberFolder,
    CustomRootNumberFolder
}

public enum CrossVolumeVerificationMode
{
    FullSha256,
    FileSizeOnly
}

public sealed record OrganizationOptions
{
    public OrganizationOptions(bool createMovieFolder, bool renameVideo)
        : this(
            createMovieFolder
                ? OrganizationTargetMode.SourceNumberFolder
                : OrganizationTargetMode.VideoDirectory,
            renameVideo,
            crossVolumeVerification: CrossVolumeVerificationMode.FullSha256)
    {
    }

    public OrganizationOptions(
        OrganizationTargetMode targetMode,
        bool renameVideo,
        string? customRootDirectory = null,
        CrossVolumeVerificationMode crossVolumeVerification = CrossVolumeVerificationMode.FullSha256)
    {
        TargetMode = targetMode;
        RenameVideo = renameVideo;
        CustomRootDirectory = customRootDirectory;
        CrossVolumeVerification = Enum.IsDefined(crossVolumeVerification)
            ? crossVolumeVerification
            : CrossVolumeVerificationMode.FullSha256;
    }

    public OrganizationTargetMode TargetMode { get; }

    public bool RenameVideo { get; }

    public string? CustomRootDirectory { get; }

    public CrossVolumeVerificationMode CrossVolumeVerification { get; }

    public bool CreateMovieFolder => TargetMode is not OrganizationTargetMode.VideoDirectory;

    public bool UsesCustomRoot => TargetMode is OrganizationTargetMode.CustomRootNumberFolder;

    public void Deconstruct(out bool createMovieFolder, out bool renameVideo)
    {
        createMovieFolder = CreateMovieFolder;
        renameVideo = RenameVideo;
    }
}

public sealed record OrganizationPathPlan(
    string SourceVideoPath,
    string SourceDirectory,
    string NormalizedId,
    string TargetRootDirectory,
    string TargetDirectory,
    string TargetBaseName,
    string TargetVideoPath,
    bool UsesCustomRoot,
    bool RequiresVerifiedCopy);

public enum PlannedChangeKind
{
    CreateFolder,
    MoveVideo,
    RenameVideo,
    MoveAndRenameVideo,
    CopyAndVerifyVideo,
    CopyVideo,
    CreateFile,
    OverwriteFile,
    UpdateFile,
    KeepFile,
    ReplaceImage,
    RemoveFile
}

public sealed record PlannedFileChange(
    PlannedChangeKind Kind,
    string Description,
    string DestinationPath,
    string? SourcePath = null,
    bool RequiresOverwrite = false,
    bool IsBlocking = false);

public sealed record VideoFileTransfer(
    string SourcePath,
    string TargetPath,
    int? PartNumber,
    bool RequiresVerifiedCopy)
{
    public bool WillMove => !JavMetaLite.Core.Services.FileSystemPathSemantics.PathsEqual(SourcePath, TargetPath);
    internal Services.VideoSourceSnapshot? PreviewSource { get; init; }

    internal void VerifySource(Microsoft.Win32.SafeHandles.SafeFileHandle? handle = null)
    {
        if (PreviewSource is null) throw new IOException("Missing movie preview: " + SourcePath);
        PreviewSource.Verify(SourcePath, handle);
    }
}

public sealed record SavePlan(
    string SourceVideoPath,
    string TargetVideoPath,
    string TargetDirectory,
    string TargetBaseName,
    SaveOptions SaveOptions,
    OrganizationOptions OrganizationOptions,
    IReadOnlyList<PlannedFileChange> Changes,
    IReadOnlyList<string> OverwriteConflicts,
    IReadOnlyList<string> BlockingConflicts)
{
    public SaveOptions OutputGenerationOptions { get; init; } = SaveOptions;

    internal MovieMetadata? ReviewedMetadata { get; init; }

    public LocalSaveContext? LocalContext { get; init; }

    public NfoWriteContext? NfoWriteContext { get; init; }

    public string OutputAnchorPath { get; init; } = TargetVideoPath;

    public OutputNamingMode OutputNamingMode { get; init; } = OutputNamingMode.VideoBase;

    public OutputFileNames? OutputFileNames { get; init; }

    public IReadOnlyList<VideoFileTransfer> VideoTransfers { get; init; } =
        [new(SourceVideoPath, TargetVideoPath, null, false)];

    public IReadOnlyList<LocalSidecarTransfer> SidecarTransfers { get; init; } = [];

    public IReadOnlyList<SourceFileExpectation> SourceFileExpectations { get; init; } = [];

    // Every planned sidecar write has an occupancy snapshot, including absent targets.
    public IReadOnlyList<TargetFileExpectation> PreviewTargetExpectations { get; init; } = [];

    public IReadOnlyList<string> SourcePathsToRetire { get; init; } = [];

    public IReadOnlyList<string>? ExtrafanartSourceLocations { get; init; }

    public bool RequiresVerifiedVideoCopy { get; init; }

    public long CrossVolumeVideoBytes { get; init; }

    public bool HasBlockingConflicts => BlockingConflicts.Count > 0;

    public bool VideoWillMove => VideoTransfers.Any(transfer => transfer.WillMove);

    public bool HasActualChanges => VideoWillMove || Changes.Any(change =>
        change.Kind is not PlannedChangeKind.KeepFile);
}

public sealed record LocalSaveContext(
    LocalMetadataBundle? MetadataBundle,
    ArtworkCoverCandidate? LocalArtwork,
    ArtworkCoverCandidate? SelectedArtwork)
{
    public IReadOnlyList<string> LocalExtrafanartPaths { get; init; } = [];

    public bool CanReplaceLocalExtrafanart { get; init; }
}

public enum LocalSidecarRole
{
    Nfo,
    Poster,
    Fanart,
    Extrafanart
}

public sealed record LocalSidecarTransfer(
    LocalSidecarRole Role,
    string SourcePath,
    string DestinationPath,
    string ExpectedSha256);

public sealed record SourceFileExpectation(
    string Path,
    string ExpectedSha256,
    string Description);

public sealed record TargetFileExpectation(string Path, bool Exists, string? ExpectedSha256);

public sealed record TemporaryCleanupIssue(string Path, string Error);

// Actual staged/verified bytes published by this transaction, not bytes reread
// from public paths after commit. Size-only Windows copies have no SHA evidence.
public sealed record CommittedFileFingerprint(string Path, long Length, long WriteTicks, string Sha256);

public sealed record OrganizedSaveResult(
    SaveResult Outputs,
    string VideoPath,
    bool VideoMoved)
{
    public IReadOnlyList<string> VideoPaths { get; init; } = [VideoPath];
    public IReadOnlyList<CommittedFileFingerprint> CommittedFiles { get; init; } = [];
    public IReadOnlyList<TemporaryCleanupIssue> CleanupIssues { get; internal set; } = [];

    // Commit has already succeeded; journal/reload cleanup cannot turn it into a failed movie.
    public OrganizedSaveResult WithAdditionalCleanupIssues(IEnumerable<TemporaryCleanupIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        return this with { CleanupIssues = CleanupIssues.Concat(issues).ToArray() };
    }
}

public enum FileTransactionStage
{
    Preparing,
    CopyingMovie,
    VerifyingMovie,
    Committing,
    RetiringSource,
    RetiringSourceFast,
    Completed,
    VerifyingSource
}

public sealed record FileTransactionProgress(
    FileTransactionStage Stage,
    string Message,
    long BytesProcessed = 0,
    long TotalBytes = 0,
    string? TemporaryPath = null)
{
    // Increment since the last byte report, across file and phase boundaries.
    public long BytesAdvanced { get; init; }

    public int Percentage => TotalBytes <= 0
        ? 0
        : (int)Math.Clamp(BytesProcessed * 100L / TotalBytes, 0, 100);
}
