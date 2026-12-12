using System.IO;
using System.Net.Http;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;

namespace JavMetaLite.RegressionTests;

internal static partial class SaveSafetyRegressionTests
{
    private static Task PreviewSourceReplaced() => ReplacedSource(false);
    private static Task CommittingSourceReplaced() => ReplacedSource(true);

    internal static async Task RejectPreservedTimestamps(string? root)
    {
        using var workspace = new TestWorkspace("preview-in-place", root);
        var paths = Movies(workspace, true);
        var source = paths[^1];
        var bytes = new byte[128 * 1024];
        File.WriteAllBytes(source, bytes);
        var write = File.GetLastWriteTimeUtc(source);
        var movie = Metadata();
        var plan = FileOrganizationService.BuildPlan(paths, movie, NfoOnly, new(true, false));
        var onNtfs = new DriveInfo(Path.GetPathRoot(source)!).DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
        // Allow a distinct metadata timestamp even with a coarse system clock.
        await Task.Delay(35);
        // NTFS can detect a change outside the sampled regions. On other volumes
        // exercise the midpoint sample without relying on a changed file ID.
        bytes[onNtfs ? 16384 : bytes.Length / 2] = 1;
        File.WriteAllBytes(source, bytes);
        File.SetLastWriteTimeUtc(source, write);
        using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
        await AssertEx.ThrowsAsync<PreviewFileChangedException>(() => new FileOrganizationService(output)
            .ExecuteAsync(plan, movie, false, default), "The changed last part was moved.");
        AssertEx.True(bytes.SequenceEqual(File.ReadAllBytes(source)), "Last CD changed.");
        AssertEx.FileExists(paths[0]);
        foreach (var part in plan.VideoTransfers) AssertEx.FileDoesNotExist(part.TargetPath);
        workspace.AssertNoTemporaryArtifacts();
    }

    private static async Task ReplacedSource(bool duringCommit)
    {
        foreach (var multipart in new[] { false, true })
        foreach (var operation in new[] { "move", "copy", "fast", "in-place" })
        {
            using var workspace = new TestWorkspace("preview-movie");
            var paths = Movies(workspace, multipart);
            var hashes = paths.Select(AssertEx.Sha256).ToArray();
            var movie = Metadata();
            var options = new OrganizationOptions(operation == "in-place"
                    ? OrganizationTargetMode.VideoDirectory : OrganizationTargetMode.SourceNumberFolder,
                renameVideo: false, crossVolumeVerification: operation == "fast"
                    ? CrossVolumeVerificationMode.FileSizeOnly : CrossVolumeVerificationMode.FullSha256);
            var plan = FileOrganizationService.BuildPlan(paths, movie, NfoOnly, options)
                with { RequiresVerifiedVideoCopy = operation is "copy" or "fast" };
            var prior = paths[^1] + ".original";
            byte[] replacement = [42, 43, 44, 45];
            void Replace()
            {
                var stamp = File.GetLastWriteTimeUtc(paths[^1]);
                File.Move(paths[^1], prior);
                File.WriteAllBytes(paths[^1], replacement);
                File.SetLastWriteTimeUtc(paths[^1], stamp);
            }
            if (!duringCommit) Replace();
            var progress = new InlineProgress<FileTransactionProgress>(p =>
            {
                if (duringCommit && p.Stage == FileTransactionStage.Committing) Replace();
            });
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
            await AssertEx.ThrowsAsync<PreviewFileChangedException>(() => new FileOrganizationService(output)
                .ExecuteAsync(plan, movie, false, default, progress), $"Unexpectedly saved a replacement: {operation}, multipart={multipart}");
            AssertEx.Equal(hashes[^1], AssertEx.Sha256(prior));
            AssertEx.True(File.ReadAllBytes(paths[^1]).SequenceEqual(replacement), "Replaced file was moved or altered.");
            if (multipart) AssertEx.Equal(hashes[0], AssertEx.Sha256(paths[0]));
            foreach (var transfer in plan.VideoTransfers.Where(t => t.WillMove)) AssertEx.FileDoesNotExist(transfer.TargetPath);
            foreach (var target in plan.PreviewTargetExpectations) AssertEx.FileDoesNotExist(target.Path);
            workspace.AssertNoTemporaryArtifacts();
        }
    }

    private static async Task GeneratedOutputsChanged()
    {
        foreach (var multipart in new[] { false, true })
        foreach (var copy in new[] { true, false })
        foreach (var role in new[] { "nfo", "poster", "fanart", "still" })
        {
            using var workspace = new TestWorkspace("generated-bytes");
            var paths = Movies(workspace, multipart);
            var hashes = paths.Select(AssertEx.Sha256).ToArray();
            var folder = workspace.CreateDirectory("incoming", "DEMO-102");
            var existing = Path.Combine(folder, multipart ? "movie.nfo" : "DEMO-102.nfo");
            const string old = "<movie><title>Approved original</title></movie>";
            File.WriteAllText(existing, old);
            var movie = Metadata();
            movie.CoverUrl = "https://images.invalid/cover.jpg";
            movie.ScreenshotUrls = ["https://images.invalid/still.jpg"];
            var plan = FileOrganizationService.BuildPlan(paths, movie, new(true, true, true, true, false, false),
                new(true, true)) with { RequiresVerifiedVideoCopy = copy };
            var name = role switch
            {
                "nfo" => Path.GetFileName(existing),
                "still" => "fanart1.jpg",
                _ => (multipart ? "" : "DEMO-102-") + role + ".jpg"
            };
            var changed = false;
            var progress = new InlineProgress<FileTransactionProgress>(p =>
            {
                if (p.Stage != FileTransactionStage.Committing) return;
                var root = Directory.EnumerateDirectories(copy ? folder : Path.GetDirectoryName(paths[0])!,
                    ".JavMetaLite-*.tmp").Single();
                var path = Directory.EnumerateFiles(root, name, SearchOption.AllDirectories).Single();
                var time = File.GetLastWriteTimeUtc(path);
                var bytes = File.ReadAllBytes(path);
                bytes[bytes.Length / 2] ^= 255;
                File.WriteAllBytes(path, bytes);
                File.SetLastWriteTimeUtc(path, time);
                changed = true;
            });
            using var http = new HttpClient(new StaticImageHandler(TestImageFactory.CreateJpeg()));
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance, http);
            await AssertEx.ThrowsAsync<PreviewFileChangedException>(() => new FileOrganizationService(output)
                .ExecuteAsync(plan, movie, true, default, progress), $"Published changed {role} bytes.");
            AssertEx.True(changed, "Missing staged output.");
            AssertEx.Equal(old, File.ReadAllText(existing));
            AssertEx.True(paths.Select(AssertEx.Sha256).SequenceEqual(hashes), "Lost a source part.");
            AssertEx.Equal(existing, Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Single());
            workspace.AssertNoTemporaryArtifacts();
        }
    }

    private static async Task RollbackPreservesOtherDirectories()
    {
        foreach (var multipart in new[] { false, true })
        foreach (var copy in new[] { false, true })
        foreach (var existing in new[] { false, true })
        {
            using var workspace = new TestWorkspace("rollback-folders");
            var paths = Movies(workspace, multipart);
            if (existing) workspace.CreateDirectory("incoming", "DEMO-102", "extrafanart");
            var movie = Metadata();
            movie.ScreenshotUrls = ["https://images.invalid/still.jpg"];
            var plan = FileOrganizationService.BuildPlan(paths, movie, NfoOnly with { DownloadExtrafanart = true },
                new(true, true)) with { RequiresVerifiedVideoCopy = copy };
            var foreign = Path.Combine(plan.TargetDirectory, "user-created");
            var progress = new InlineProgress<FileTransactionProgress>(p =>
            {
                if (p.Stage != FileTransactionStage.Completed) return;
                Directory.CreateDirectory(foreign);
                throw new IOException("Injected final failure");
            });
            using var http = new HttpClient(new StaticImageHandler(TestImageFactory.CreateJpeg()));
            using var output = new OutputService(WindowsArtworkImageProcessor.Instance, http);
            var error = await AssertEx.ThrowsAsync<IOException>(() => new FileOrganizationService(output)
                .ExecuteAsync(plan, movie, false, default, progress), "Expected rollback.");
            AssertEx.Equal("Injected final failure", error.Message);
            AssertEx.True(Directory.Exists(foreign), "Rollback removed an unrelated empty directory.");
            AssertEx.Equal(existing, Directory.Exists(Path.Combine(plan.TargetDirectory, "extrafanart")));
            AssertEx.False(Directory.EnumerateFiles(plan.TargetDirectory, "*", SearchOption.AllDirectories).Any(),
                "Rollback left published files behind.");
            foreach (var source in paths) AssertEx.FileExists(source);
            workspace.AssertNoTemporaryArtifacts();
        }
    }

    private static async Task PreserveArtworkWithoutReading()
    {
        using var workspace = new TestWorkspace("untouched-artwork");
        var paths = Movies(workspace, false);
        var movie = Metadata();
        var picture = TestImageFactory.CreateJpeg();
        var still = workspace.WriteFile("incoming/extrafanart/fanart1.jpg", picture);
        var poster = workspace.WriteFile("incoming/DEMO-102-poster.jpg", picture);
        var fanart = workspace.WriteFile("incoming/DEMO-102-fanart.jpg", picture);
        using var job = new MovieJob();
        await MovieJobLoader.LoadAsync(job, paths, WindowsArtworkImageProcessor.Instance);
        var context = job.CreateLocalSaveContext();
        using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
        using (File.Open(still, FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(poster, FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(fanart, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var plan = FileOrganizationService.BuildPlan(paths, movie, NfoOnly, new(false, false), context);
            foreach (var path in new[] { still, poster, fanart })
            {
                AssertEx.True(plan.Changes.Any(c => c.DestinationPath == path && c.Kind == PlannedChangeKind.KeepFile),
                    "Untouched file lost its conflict protection.");
                AssertEx.False(plan.SourceFileExpectations.Any(e => e.Path == path), "Unneeded content fingerprint.");
            }
            var saved = await new FileOrganizationService(output).ExecuteAsync(plan, movie, false);
            AssertEx.FileExists(saved.Outputs.NfoPath!);
        }
        foreach (var path in new[] { still, poster, fanart })
            AssertEx.True(File.ReadAllBytes(path).SequenceEqual(picture), "Changed unselected artwork.");
        var move = FileOrganizationService.BuildPlan(paths, movie, NfoOnly, new(true, true), context);
        AssertEx.True(move.SourceFileExpectations.Any(e => e.Path == still), "Migration requires the original fingerprint.");
        File.WriteAllBytes(still, [1, 2, 3]);
        await AssertEx.ThrowsAsync<PreviewFileChangedException>(() => new FileOrganizationService(output)
            .ExecuteAsync(move, movie, false), "Changed input was migrated.");
        workspace.AssertNoTemporaryArtifacts();
    }
}
