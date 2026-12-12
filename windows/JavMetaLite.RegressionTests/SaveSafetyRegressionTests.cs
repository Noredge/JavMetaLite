using System.IO;
using System.Xml.Linq;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;
using SaveOptions = JavMetaLite.Core.Models.SaveOptions;

namespace JavMetaLite.RegressionTests;

internal static partial class SaveSafetyRegressionTests
{
    private static readonly SaveOptions NfoOnly = new(true, false, false, false, false, false);
    private static MovieMetadata Metadata() => new() { Id = "DEMO-102", Title = "Reviewed title" };
    private static string[] Movies(TestWorkspace workspace, bool multipart) => multipart
        ? [workspace.WriteFile("incoming/DEMO-102-CD1.mp4", [1, 2, 3, 4]), workspace.WriteFile("incoming/DEMO-102-CD2.mp4", [4, 3, 2, 1])]
        : [workspace.WriteFile("incoming/DEMO-102.mp4", [1, 2, 3, 4])];

    public static IReadOnlyList<RegressionTestCase> All { get; } =
    [
        new("save-safety", "Preview rejects a same-size movie replacement before any output changes", PreviewSourceReplaced),
        new("save-safety", "Preview rejects in-place movie updates with the same size and write time",
            () => RejectPreservedTimestamps(null)),
        new("save-safety", "All movie parts are rechecked before publishing sidecars", CommittingSourceReplaced),
        new("save-safety", "Generated NFO and image bytes survive both staging boundaries", GeneratedOutputsChanged),
        new("save-safety", "Rollback only removes empty folders created by this save", RollbackPreservesOtherDirectories),
        new("save-safety", "In-place NFO editing does not read or retire untouched artwork", PreserveArtworkWithoutReading),
        new("save-safety", "Published video shortened or missing before retirement preserves every source", PublishedTargetLost),
        new("save-safety", "Verified copy catches equal-size edits with restored timestamps", PublishedTargetRewritten),
        new("save-safety", "Moving a file never adopts an identical replacement at the new name",
            () => RejectReplacementDuringMove(null)),
        new("save-safety", "Full verification reports each byte once per pass and drains parallel readers", FullCopyProgress),
        new("save-safety", "Cancellation and observer failure during overlapping I/O preserve every original", InterruptFullCopy),
        new("save-safety", "Parallel verification rejects equal-length changes to either file of the last CD", ChangedLargePart),
        new("save-safety", "Size-only copy detects changed and replaced sources", FastSourceChanged),
        new("save-safety", "No overwrite permission survives a late target race", LateUnapprovedTarget),
        new("save-safety", "Overwrite approval belongs to the exact target seen in the preview", ChangedApprovedTarget),
        new("save-safety", "Overwriting one file does not approve another new file", PerPathOverwrite),
        new("save-safety", "A migrated NFO changed in staging or after publication retains the original", MigratedNfo),
        new("save-safety", "Saved NFO uses the reviewed metadata even after a live edit", SaveSnapshot),
        new("save-safety", "Changing IDs detaches online data and retains local XML and manual fields", ReviewReset),
        new("save-safety", "Shared stills survive a movie move without importing its sibling", SharedStills),
        new("save-safety", "Another movie arriving after preview prevents still retirement", LateSibling),
        new("save-safety", "Shared folders reject in-place and incoming still writes", SharedStillWrites),
        new("save-safety", "Editing a title preserves extensions with identical local names", NamespacedXml),
        new("save-safety", "Editing and clearing fields preserves embedded extension data", NestedXml),
        new("save-safety", "Changing actor order moves complete actor nodes", ActorOrder),
        new("save-safety", "Reordering actors preserves multiple roles and unknown actor records", ActorRoles)
    ];

    private static Task PublishedTargetLost() => ForTransfers(["short", "missing", "replace-target"], Enum.GetValues<CrossVolumeVerificationMode>());
    private static Task PublishedTargetRewritten() => ForTransfers(["same-size"], [CrossVolumeVerificationMode.FullSha256]);
    private static Task FastSourceChanged() => ForTransfers(["append", "replace-source"], [CrossVolumeVerificationMode.FileSizeOnly]);

    internal static async Task RejectReplacementDuringMove(string? parent)
    {
        using var workspace = new TestWorkspace("move-identity", parent);
        var staged = workspace.WriteFile("stage/movie.mp4", [7, 8, 9]);
        var target = workspace.PathOf("movie.mp4");
        var original = workspace.PathOf("original.mp4");
        var hash = AssertEx.Sha256(staged);
        var ownership = TransactionFileOwnership.Capture(staged, target, workspace.PathOf("stage"), hash);
        await AssertEx.ThrowsAsync<IOException>(() => ownership.MoveAsync(staged, target, () =>
        {
            // Swap names between the successful rename and its ownership check.
            // A fresh lookup of the target alone would accept the clone.
            File.Move(target, original);
            File.Copy(original, target);
            File.SetLastWriteTimeUtc(target, ownership.LastWriteTimeUtc);
        }), "The transaction adopted a different file.");
        AssertEx.Equal(ownership.LastWriteTimeUtc, File.GetLastWriteTimeUtc(target));
        AssertEx.Equal(hash, AssertEx.Sha256(original));
        AssertEx.Equal(hash, AssertEx.Sha256(target));
        await AssertEx.ThrowsAsync<IOException>(() => ownership.RetireAsync(original, null),
            "Rollback removed an external replacement.");
        AssertEx.FileExists(target);
    }

    private static (SavePlan Plan, MovieMetadata Metadata, string[] Hashes) LargeCopy(TestWorkspace workspace)
    {
        var paths = Movies(workspace, true);
        for (int i = 0; i < paths.Length; i++)
        {
            // Unequal, non-block-aligned inputs larger than the parallel threshold.
            var bytes = new byte[(5 + 2 * i) * 1024 * 1024 + 17 + i];
            new Random(928 + i).NextBytes(bytes);
            File.WriteAllBytes(paths[i], bytes);
        }
        var metadata = Metadata();
        var plan = FileOrganizationService.BuildPlan(paths, metadata, NfoOnly, new(true, true))
            with { RequiresVerifiedVideoCopy = true };
        return (plan, metadata, paths.Select(AssertEx.Sha256).ToArray());
    }

    private static async Task FullCopyProgress()
    {
        using var workspace = new TestWorkspace("full-progress");
        var (plan, metadata, hashes) = LargeCopy(workspace);
        long bytes = plan.VideoTransfers.Sum(item => new FileInfo(item.SourcePath).Length);
        var reports = new List<FileTransactionProgress>();
        int reporting = 0;
        var progress = new InlineProgress<FileTransactionProgress>(update =>
        {
            AssertEx.Equal(1, Interlocked.Increment(ref reporting), "Concurrent calls to a synchronous progress sink.");
            if (update.Stage == FileTransactionStage.VerifyingSource) Thread.Sleep(1);
            reports.Add(update);
            Interlocked.Decrement(ref reporting);
        });
        using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
        var saved = await new FileOrganizationService(output).ExecuteAsync(plan, metadata, false, default, progress);
        long Advanced(FileTransactionStage stage) => reports.Where(p => p.Stage == stage).Sum(p => p.BytesAdvanced);
        AssertEx.Equal(bytes, Advanced(FileTransactionStage.CopyingMovie));
        AssertEx.Equal(bytes, Advanced(FileTransactionStage.VerifyingMovie));
        AssertEx.Equal(2 * bytes, Advanced(FileTransactionStage.VerifyingSource));
        long previous = 0;
        int completedPairs = 0;
        foreach (var update in reports.Where(p => p.Stage == FileTransactionStage.VerifyingSource))
        {
            AssertEx.True(update.TemporaryPath is null, "Public video registered for temporary cleanup.");
            AssertEx.Equal(previous + update.BytesAdvanced, update.BytesProcessed);
            AssertEx.True(update.BytesProcessed <= update.TotalBytes && update.BytesAdvanced > 0, "Invalid progress.");
            previous = update.BytesProcessed;
            if (previous != update.TotalBytes) continue;
            previous = 0;
            completedPairs++;
        }
        AssertEx.Equal(2, completedPairs);
        AssertEx.True(saved.VideoPaths.Select(AssertEx.Sha256).SequenceEqual(hashes), "A copy lost or reordered bytes.");
        foreach (var path in saved.VideoPaths)
        {
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        workspace.AssertNoTemporaryArtifacts();
    }

    private static async Task InterruptFullCopy()
    {
        foreach (var stage in new[] { FileTransactionStage.CopyingMovie, FileTransactionStage.VerifyingMovie, FileTransactionStage.VerifyingSource })
        foreach (bool fail in new[] { false, true })
        {
            using var workspace = new TestWorkspace("full-interruption");
            var (plan, metadata, hashes) = LargeCopy(workspace);
            using var cancel = new CancellationTokenSource();
            var interrupted = false;
            var progress = new InlineProgress<FileTransactionProgress>(update =>
            {
                if (interrupted || update.Stage != stage || update.BytesProcessed <= 0 || update.BytesProcessed >= update.TotalBytes) return;
                interrupted = true;
                if (fail) throw new IOException("Synthetic progress failure");
                cancel.Cancel();
            });
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            Task Execute() => new FileOrganizationService(output).ExecuteAsync(plan, metadata, false, cancel.Token, progress);
            if (fail) await AssertEx.ThrowsAsync<IOException>(Execute, "A progress failure was swallowed.");
            else await AssertEx.ThrowsAsync<OperationCanceledException>(Execute, "Cancellation was ignored.");
            AssertEx.True(interrupted, $"Missing intermediate progress for {stage}.");
            for (int i = 0; i < plan.VideoTransfers.Count; i++)
            {
                var part = plan.VideoTransfers[i];
                AssertEx.Equal(hashes[i], AssertEx.Sha256(part.SourcePath));
                AssertEx.FileDoesNotExist(part.TargetPath);
                using var exclusive = File.Open(part.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            workspace.AssertNoTemporaryArtifacts();
        }
    }

    private static async Task ChangedLargePart()
    {
        foreach (bool changeTarget in new[] { false, true })
        {
            using var workspace = new TestWorkspace("full-last-cd");
            var (plan, metadata, hashes) = LargeCopy(workspace);
            var last = plan.VideoTransfers.Last();
            string? changedHash = null;
            var progress = new InlineProgress<FileTransactionProgress>(update =>
            {
                if (update.Stage != FileTransactionStage.RetiringSource) return;
                var path = changeTarget ? last.TargetPath : last.SourcePath;
                var saved = File.GetLastWriteTimeUtc(path);
                using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    file.Seek(-1, SeekOrigin.End);
                    var value = file.ReadByte();
                    file.Seek(-1, SeekOrigin.End);
                    file.WriteByte((byte)(value ^ 255));
                }
                File.SetLastWriteTimeUtc(path, saved);
                changedHash = AssertEx.Sha256(path);
            });
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            var error = await AssertEx.ThrowsAsync<FileRecoveryException>(() => new FileOrganizationService(output)
                .ExecuteAsync(plan, metadata, false, default, progress), "A late change was not detected.");
            AssertEx.True(changedHash is not null && error.RecoveryPaths.Any(Directory.Exists), "No recovery evidence.");
            AssertEx.Equal(hashes[0], AssertEx.Sha256(plan.VideoTransfers[0].SourcePath));
            AssertEx.Equal(changeTarget ? hashes[1] : changedHash, AssertEx.Sha256(last.SourcePath));
            AssertEx.Equal(changeTarget ? changedHash : hashes[1], AssertEx.Sha256(last.TargetPath));
        }
    }

    private static async Task ForTransfers(string[] mutations, CrossVolumeVerificationMode[] modes)
    {
        foreach (var multipart in new[] { false, true })
        foreach (var mode in modes)
        foreach (var mutation in mutations)
        {
            using var workspace = new TestWorkspace("copy-retirement");
            var paths = Movies(workspace, multipart);
            var original = paths.ToDictionary(path => path, File.ReadAllBytes);
            var metadata = Metadata();
            var plan = FileOrganizationService.BuildPlan(paths, metadata, NfoOnly, new OrganizationOptions(
                OrganizationTargetMode.SourceNumberFolder, true, crossVolumeVerification: mode)) with { RequiresVerifiedVideoCopy = true };
            var last = plan.VideoTransfers.Last();
            var target = last.TargetPath;
            var invoked = false;
            var progress = new InlineProgress<FileTransactionProgress>(p =>
            {
                if (invoked || p.Stage is not (FileTransactionStage.RetiringSource or FileTransactionStage.RetiringSourceFast)) return;
                invoked = true;
                var path = mutation is "append" or "replace-source" ? last.SourcePath : target;
                var timestamp = File.GetLastWriteTimeUtc(path);
                if (mutation == "missing") File.Move(path, path + ".moved");
                else if (mutation == "append") File.AppendAllText(path, "more data");
                else
                {
                    if (mutation.StartsWith("replace-")) File.Move(path, path + ".old");
                    File.WriteAllBytes(path, mutation == "short" ? [9] : [9, 8, 7, 6]);
                    File.SetLastWriteTimeUtc(path, timestamp);
                }
            });

            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            var error = await AssertEx.ThrowsAsync<FileRecoveryException>(() => new FileOrganizationService(output)
                .ExecuteAsync(plan, metadata, false, default, progress), $"Unsafe retirement: {mutation}, {multipart}, {mode}");
            AssertEx.True(invoked && error.RecoveryPaths.Any(Directory.Exists), "Recovery evidence was discarded.");
            foreach (var source in paths)
            {
                AssertEx.FileExists(source);
                if (source != last.SourcePath || mutation is not ("append" or "replace-source"))
                    AssertEx.True(original[source].SequenceEqual(File.ReadAllBytes(source)), "Original video changed.");
            }
            if (mutation is "append" or "replace-source")
            {
                AssertEx.True(original[last.SourcePath].SequenceEqual(File.ReadAllBytes(target)), "Verified fallback lost.");
                AssertEx.True(File.ReadAllBytes(last.SourcePath).Length > 4 || File.ReadAllBytes(last.SourcePath)[0] == 9, "External source lost.");
            }
            else if (mutation == "missing") AssertEx.FileExists(target + ".moved");
            else AssertEx.Equal((byte)9, File.ReadAllBytes(target)[0], "External output lost.");
            if (multipart) AssertEx.FileDoesNotExist(plan.VideoTransfers[0].TargetPath);
        }
    }

    private static Task LateUnapprovedTarget() => TargetChanged(false, false);
    private static Task ChangedApprovedTarget() => TargetChanged(true, false);
    private static Task PerPathOverwrite() => TargetChanged(false, true);

    private static async Task TargetChanged(bool existing, bool secondFile)
    {
        foreach (var multipart in new[] { false, true })
        {
            using var workspace = new TestWorkspace("preview-write");
            var paths = Movies(workspace, multipart);
            var folder = workspace.CreateDirectory("incoming", "DEMO-102");
            var metadata = Metadata();
            var nfo = Path.Combine(folder, multipart ? "movie.nfo" : "DEMO-102.nfo");
            var poster = Path.Combine(folder, multipart ? "poster.jpg" : "DEMO-102-poster.jpg");
            const string baseline = "<movie><title>Before</title></movie>";
            const string external = "<movie><title>Latest</title></movie>";
            if (existing || secondFile) File.WriteAllText(nfo, baseline);
            if (secondFile) metadata.CoverUrl = workspace.WriteFile("image.jpg", TestImageFactory.CreateJpeg());
            var plan = FileOrganizationService.BuildPlan(paths, metadata, NfoOnly with { DownloadPoster = secondFile }, new(true, false));
            AssertEx.Equal(existing || secondFile ? 1 : 0, plan.OverwriteConflicts.Count);
            if (existing) File.WriteAllText(nfo, external);
            if (secondFile) File.WriteAllText(poster, "external image");
            var progress = new InlineProgress<FileTransactionProgress>(p =>
            {
                if (!existing && !secondFile && p.Stage == FileTransactionStage.Committing) File.WriteAllText(nfo, external);
            });
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            await AssertEx.ThrowsAsync<IOException>(() => new FileOrganizationService(output)
                .ExecuteAsync(plan, metadata, existing || secondFile, default, progress), "A changed target was overwritten.");
            AssertEx.Equal(secondFile ? baseline : external, File.ReadAllText(nfo));
            if (secondFile) AssertEx.Equal("external image", File.ReadAllText(poster));
            foreach (var path in paths) AssertEx.FileExists(path);
            workspace.AssertNoTemporaryArtifacts();
        }
    }

    private static async Task MigratedNfo()
    {
        foreach (var multipart in new[] { false, true })
        foreach (var duringStage in new[] { false, true })
        {
            using var workspace = new TestWorkspace("migrated-nfo");
            var paths = Movies(workspace, multipart);
            var nfo = multipart ? Path.Combine(Path.GetDirectoryName(paths[0])!, "movie.nfo") : Path.ChangeExtension(paths[0], ".nfo");
            const string xml = "<movie><id>DEMO-102</id><title>Original</title>" +
                "<uniqueid type=\"javnumber\" default=\"true\">DEMO-102</uniqueid></movie>";
            var changed = xml.Replace("Original", "External");
            File.WriteAllText(nfo, xml);
            using var job = new MovieJob();
            await MovieJobLoader.LoadAsync(job, paths, WindowsArtworkImageProcessor.Instance);
            var plan = FileOrganizationService.BuildPlan(job.VideoPaths, job.Metadata, NfoOnly, new(true, false),
                job.CreateLocalSaveContext()) with { RequiresVerifiedVideoCopy = true };
            var target = plan.SidecarTransfers.Single(t => t.Role == LocalSidecarRole.Nfo).DestinationPath;
            var injected = false;
            var progress = new InlineProgress<FileTransactionProgress>(report =>
            {
                if (injected || report.Stage != (duringStage ? FileTransactionStage.Committing : FileTransactionStage.RetiringSource))
                    return;
                var path = duringStage ? Directory.EnumerateFiles(plan.TargetDirectory, "*.nfo", SearchOption.AllDirectories).Single() : target;
                var timestamp = File.GetLastWriteTimeUtc(path);
                File.WriteAllText(path, changed);
                File.SetLastWriteTimeUtc(path, timestamp);
                injected = true;
            });
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            await AssertEx.ThrowsAsync<IOException>(() => new FileOrganizationService(output)
                .ExecuteAsync(plan, job.Metadata, false, default, progress), "Changed migrated NFO was accepted.");
            AssertEx.True(injected, "The copy did not reach the injection point.");
            AssertEx.Equal(xml, File.ReadAllText(nfo));
            if (duringStage) AssertEx.FileDoesNotExist(target);
            else AssertEx.Equal(changed, File.ReadAllText(target));
            foreach (var source in paths) AssertEx.FileExists(source);
        }
    }

    private static async Task SaveSnapshot()
    {
        foreach (var multipart in new[] { false, true })
        {
            using var workspace = new TestWorkspace("save-snapshot");
            var paths = Movies(workspace, multipart);
            var metadata = Metadata();
            metadata.ActorsText = "Reviewed";
            metadata.Actors = [new("Reviewed", "https://images.invalid/first.png")];
            var plan = FileOrganizationService.BuildPlan(paths, metadata, NfoOnly, new(true, true));
            metadata.Id = "OTHER-100";
            metadata.Title = "Other movie";
            metadata.ActorsText = "Other";
            ((ActorMetadata[])metadata.Actors)[0] = new("Reviewed", "https://images.invalid/other.png");
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            var result = await new FileOrganizationService(output).ExecuteAsync(plan, metadata, false);
            var xml = XDocument.Load(result.Outputs.NfoPath!).Root!;
            AssertEx.Equal("DEMO-102", xml.Element("id")!.Value);
            AssertEx.Equal("Reviewed title", xml.Element("title")!.Value);
            AssertEx.Equal("Reviewed", xml.Element("actor")!.Element("name")!.Value);
            AssertEx.Equal("https://images.invalid/first.png", xml.Element("actor")!.Element("thumb")!.Value);
        }
    }

    private static async Task ReviewReset()
    {
        foreach (var local in new[] { false, true })
        {
            using var workspace = new TestWorkspace("review-reset");
            var path = Movies(workspace, false)[0];
            var nfo = Path.ChangeExtension(path, ".nfo");
            if (local)
                File.WriteAllText(nfo, "<movie><id>DEMO-102</id><title>Original</title><website>local</website>" +
                    "<private>preserve</private></movie>");
            using var job = new MovieJob();
            await MovieJobLoader.LoadAsync(job, path, WindowsArtworkImageProcessor.Instance);
            var baseline = job.LocalMetadataBundle;
            var online = Metadata();
            online.SourceName = "libredmm";
            online.SourceUrl = "https://provider.invalid/DEMO-102";
            online.ScreenshotUrls = ["https://provider.invalid/still.jpg"];
            job.ApplyOnlineSources(online, []);
            job.Metadata.Plot = "Edited by hand";
            job.ChangeReviewedId("demo102");
            AssertEx.Equal(online.Title, job.Metadata.Title);
            AssertEx.Equal(online.SourceUrl, job.Metadata.SourceUrl);
            job.ChangeReviewedId("NEXT-208");
            AssertEx.Equal(local ? "Original" : "", job.Metadata.Title);
            AssertEx.Equal(local ? "local" : "", job.Metadata.SourceUrl);
            AssertEx.Equal("Edited by hand", job.Metadata.Plot);
            AssertEx.Equal(0, job.AvailableScreenshotUrls.Count);
            AssertEx.True(ReferenceEquals(baseline, job.LocalMetadataBundle), "The local XML baseline changed.");
            AssertEx.True(job.SourceResults.All(s => s.SourceName == "local-nfo"), "Old online sources survived the ID change.");
            await SaveInPlace(job);
            var xml = XDocument.Load(nfo).Root!;
            AssertEx.Equal("NEXT-208", xml.Element("id")!.Value);
            AssertEx.Equal("Edited by hand", xml.Element("plot")!.Value);
            if (local) AssertEx.Equal("preserve", xml.Element("private")!.Value);
        }
    }

    private static async Task SharedStills()
    {
        foreach (var multipart in new[] { false, true })
        foreach (var shared in new[] { false, true })
        {
            using var workspace = new TestWorkspace("shared-stills");
            var paths = Movies(workspace, multipart);
            if (shared) workspace.WriteFile("incoming/OTHER-201.mp4", [1]);
            var image = TestImageFactory.CreateJpeg();
            var source = workspace.WriteFile("incoming/extrafanart/fanart1.jpg", image);
            using var job = new MovieJob();
            await MovieJobLoader.LoadAsync(job, paths, WindowsArtworkImageProcessor.Instance);
            AssertEx.Equal(source, job.LocalExtrafanartPaths.Single());
            var plan = FileOrganizationService.BuildPlan(paths, job.Metadata, NfoOnly, new(true, true), job.CreateLocalSaveContext());
            AssertEx.True(!plan.HasBlockingConflicts, "Organizing only the movie and NFO should remain possible.");
            var target = Path.Combine(plan.TargetDirectory, "extrafanart", Path.GetFileName(source));
            AssertEx.Equal(!shared, plan.SourcePathsToRetire.Contains(source));
            AssertEx.True(plan.Changes.Any(c => c.Kind == PlannedChangeKind.KeepFile &&
                c.DestinationPath == (shared ? source : target)), "Preview should show where the still will remain.");
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            var result = await new FileOrganizationService(output).ExecuteAsync(plan, job.Metadata, false);
            AssertEx.FileExists(result.Outputs.NfoPath!);
            AssertEx.Equal(shared, File.Exists(source));
            AssertEx.Equal(!shared, File.Exists(target));
            AssertEx.True(File.ReadAllBytes(shared ? source : target).SequenceEqual(image), "Original still bytes changed.");
            workspace.AssertNoTemporaryArtifacts();
        }
    }

    private static async Task LateSibling()
    {
        foreach (var multipart in new[] { false, true })
        {
            using var workspace = new TestWorkspace("late-sibling");
            var paths = Movies(workspace, multipart);
            var source = workspace.WriteFile("incoming/extrafanart/fanart1.jpg", TestImageFactory.CreateJpeg());
            using var job = new MovieJob();
            await MovieJobLoader.LoadAsync(job, paths, WindowsArtworkImageProcessor.Instance);
            var plan = FileOrganizationService.BuildPlan(paths, job.Metadata, NfoOnly, new(true, true), job.CreateLocalSaveContext());
            var progress = new InlineProgress<FileTransactionProgress>(p =>
            {
                if (p.Stage == FileTransactionStage.Committing) workspace.WriteFile("incoming/OTHER-201.mp4", [1]);
            });
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            await AssertEx.ThrowsAsync<IOException>(() => new FileOrganizationService(output)
                .ExecuteAsync(plan, job.Metadata, false, default, progress), "A late sibling lost its shared stills.");
            AssertEx.FileExists(source);
            foreach (var path in paths) AssertEx.FileExists(path);
            workspace.AssertNoTemporaryArtifacts();
        }
    }

    private static Task SharedStillWrites()
    {
        foreach (var inPlace in new[] { false, true })
        {
            using var workspace = new TestWorkspace("shared-target");
            var paths = Movies(workspace, false);
            workspace.WriteFile(inPlace ? "incoming/OTHER-201.mp4" : "incoming/DEMO-102/OTHER-201.mp4", [1]);
            var metadata = Metadata();
            metadata.ScreenshotUrls = ["https://images.invalid/still.jpg"];
            var plan = FileOrganizationService.BuildPlan(paths, metadata,
                NfoOnly with { DownloadExtrafanart = true }, new(!inPlace, false));
            AssertEx.True(plan.HasBlockingConflicts, "Still writes would mix two movies in the same folder.");
        }
        return Task.CompletedTask;
    }

    private static async Task NamespacedXml()
    {
        foreach (var ns in new[] { "", "urn:movie" })
        foreach (var first in new[] { false, true })
        {
            using var workspace = new TestWorkspace("private-xml");
            var path = Movies(workspace, false)[0];
            var nfo = Path.ChangeExtension(path, ".nfo");
            const string extension = "<ext:title key=\"preserve\"><ext:item>Other</ext:item></ext:title>";
            const string standard = "<title>Old</title>";
            File.WriteAllText(nfo, $"<movie xmlns=\"{ns}\" xmlns:ext=\"urn:private\"><id>DEMO-102</id>" +
                (first ? extension + standard : standard + extension) + "<ext:actor><name>Foreign</name></ext:actor></movie>");
            using var job = new MovieJob();
            await MovieJobLoader.LoadAsync(job, path, WindowsArtworkImageProcessor.Instance);
            AssertEx.Equal("Old", job.Metadata.Title);
            AssertEx.Equal("", job.Metadata.ActorsText);
            AssertEx.True(job.LocalMetadataBundle!.HasUnknownXml, "Namespaced extensions must be disclosed.");
            job.Metadata.Title = "New";
            job.Metadata.ActorsText = "New actor";
            await SaveInPlace(job);
            var root = XDocument.Load(nfo).Root!;
            AssertEx.Equal("New", root.Element(XName.Get("title", ns))!.Value);
            var privateTitle = root.Element(XName.Get("title", "urn:private"))!;
            AssertEx.Equal("preserve", privateTitle.Attribute("key")!.Value);
            AssertEx.Equal("Other", privateTitle.Element(XName.Get("item", "urn:private"))!.Value);
            AssertEx.Equal("Foreign", root.Element(XName.Get("actor", "urn:private"))!.Value);
        }
    }

    private static async Task NestedXml()
    {
        using var workspace = new TestWorkspace("nested-xml");
        var path = Movies(workspace, false)[0];
        var nfo = Path.ChangeExtension(path, ".nfo");
        File.WriteAllText(nfo, """
            <movie xmlns="urn:movie" xmlns:ext="urn:private">
              <id>DEMO-102</id>
              <title ext:key="meta"><ext:title>private title</ext:title>Old<!--keep--></title>
              <plot>Edited by hand<ext:plot>private plot</ext:plot></plot>
              <uniqueid type="javnumber" default="true">DEMO-102<ext:tag>keep id</ext:tag></uniqueid>
            </movie>
            """);
        using var job = new MovieJob();
        await MovieJobLoader.LoadAsync(job, path, WindowsArtworkImageProcessor.Instance);
        AssertEx.Equal("Old", job.Metadata.Title);
        AssertEx.Equal("Edited by hand", job.Metadata.Plot);
        AssertEx.Equal("DEMO-102", job.Metadata.ContentId);
        job.Metadata.Title = "New";
        job.Metadata.Plot = "";
        await SaveInPlace(job);
        var root = XDocument.Load(nfo).Root!;
        XNamespace ext = "urn:private";
        var title = root.Element(root.Name.Namespace + "title")!;
        AssertEx.Equal("meta", title.Attribute(ext + "key")!.Value);
        AssertEx.Equal("private title", title.Element(ext + "title")!.Value);
        AssertEx.Equal("keep", title.Nodes().OfType<XComment>().Single().Value);
        AssertEx.Equal("private plot", root.Descendants(ext + "plot").Single().Value);
        AssertEx.Equal("keep id", root.Descendants(ext + "tag").Single().Value);
        await MovieJobLoader.LoadAsync(job, path, WindowsArtworkImageProcessor.Instance);
        AssertEx.Equal("New", job.Metadata.Title);
        AssertEx.Equal("", job.Metadata.Plot);
        AssertEx.Equal("DEMO-102", job.Metadata.ContentId);
    }

    private static async Task ActorOrder()
    {
        foreach (var order in new[] { "B, A", "B, New, A" })
        {
            using var workspace = new TestWorkspace("actor-order");
            var path = Movies(workspace, false)[0];
            var nfo = Path.ChangeExtension(path, ".nfo");
            File.WriteAllText(nfo, "<movie><id>DEMO-102</id><uniqueid type=\"javnumber\" default=\"true\">DEMO-102</uniqueid>" +
                "<title>First</title><actor key=\"1\"><name>A</name><role>X</role></actor><!--middle-->" +
                "<actor key=\"2\"><name>B</name><role>Y</role><thumb>local.jpg</thumb><custom>keep</custom></actor></movie>");
            using var job = new MovieJob();
            await MovieJobLoader.LoadAsync(job, path, WindowsArtworkImageProcessor.Instance);
            job.Metadata.ActorsText = order;
            await SaveInPlace(job);
            var xml = XDocument.Load(nfo);
            var actors = xml.Root!.Elements("actor").ToArray();
            AssertEx.Equal(order, string.Join(", ", actors.Select(a => a.Element("name")!.Value)));
            AssertEx.Equal("2", actors[0].Attribute("key")!.Value);
            AssertEx.Equal("Y", actors[0].Element("role")!.Value);
            AssertEx.Equal("keep", actors[0].Element("custom")!.Value);
            AssertEx.Equal("local.jpg", actors[0].Element("thumb")!.Value);
            AssertEx.Equal("X", actors[^1].Element("role")!.Value);
            AssertEx.Equal("middle", xml.Root.Nodes().OfType<XComment>().Single().Value);
            await MovieJobLoader.LoadAsync(job, path, WindowsArtworkImageProcessor.Instance);
            AssertEx.Equal(order, job.Metadata.ActorsText);
        }
    }

    private static async Task ActorRoles()
    {
        using var workspace = new TestWorkspace("actor-roles");
        var path = Movies(workspace, false)[0];
        var nfo = Path.ChangeExtension(path, ".nfo");
        File.WriteAllText(nfo, "<movie xmlns:p=\"urn:extra\"><id>DEMO-102</id><title>Cast</title>" +
            "<actor><name>A</name><role>First</role></actor><actor><p:name>Other</p:name></actor>" +
            "<actor><name>B</name><role>Guest</role></actor>" +
            "<actor><name>A</name><role>Second</role><thumb>second.jpg</thumb></actor></movie>");
        using var job = new MovieJob();
        await MovieJobLoader.LoadAsync(job, path, WindowsArtworkImageProcessor.Instance);
        job.Metadata.ActorsText = "B, A";
        await SaveInPlace(job);
        var actors = XDocument.Load(nfo).Root!.Elements("actor").ToArray();
        AssertEx.Equal("Guest,First,Second", string.Join(",", actors.Elements("role").Select(role => role.Value)));
        AssertEx.Equal("Other", actors[1].Element(XName.Get("name", "urn:extra"))!.Value);
        AssertEx.Equal("second.jpg", actors[^1].Element("thumb")!.Value);
        await MovieJobLoader.LoadAsync(job, path, WindowsArtworkImageProcessor.Instance);
        AssertEx.Equal("B, A", job.Metadata.ActorsText);
    }

    private static async Task SaveInPlace(MovieJob job)
    {
        var plan = FileOrganizationService.BuildPlan(job.VideoPaths, job.Metadata, NfoOnly, new(false, false), job.CreateLocalSaveContext());
        using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
        await new FileOrganizationService(output).ExecuteAsync(plan, job.Metadata, true);
    }
}
