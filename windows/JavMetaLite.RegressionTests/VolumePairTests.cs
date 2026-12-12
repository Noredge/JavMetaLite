using System.IO;
using System.Net.Http;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;

namespace JavMetaLite.RegressionTests;

// Opt-in integration tests. A forced copy on NTFS cannot reproduce exFAT's
// directory-entry-based file IDs changing during a successful rename.
internal static class VolumePairTests
{
    private enum Outcome { Save, Rollback, ExternalEdit, ReplacedAfterPreview }

    internal static async Task<int> RunAsync(string[] roots)
    {
        if (roots.Length != 2 || roots.Any(p => !Path.IsPathFullyQualified(p) || !Directory.Exists(p)) ||
            FileSystemPathSemantics.GetVolumeRelation(roots[0], roots[1]) != VolumeRelation.Different)
            throw new ArgumentException("Specify two existing directories on different drives.");
        var passed = 0;
        foreach (var root in roots)
        {
            if (FileSystemPathSemantics.HasSymbolicLinkComponent(root))
                throw new ArgumentException("Test directories cannot be links.");
            Console.WriteLine($"{root} ({new DriveInfo(root).DriveFormat})");
            await SaveSafetyRegressionTests.RejectReplacementDuringMove(root);
            Console.WriteLine("PASS identical replacement during move");
            passed++;
            await SaveSafetyRegressionTests.RejectPreservedTimestamps(root);
            Console.WriteLine("PASS last part edited after preview with original size and write time");
            passed++;
        }
        foreach (var (from, to) in new[] { (0, 1), (1, 0), (1, 1) })
        foreach (var mode in Enum.GetValues<CrossVolumeVerificationMode>())
        foreach (var multipart in new[] { false, true })
        foreach (var outcome in Enum.GetValues<Outcome>())
        {
            if (from == to && mode == CrossVolumeVerificationMode.FileSizeOnly) continue;
            if (outcome == Outcome.ExternalEdit && (from == to || mode == CrossVolumeVerificationMode.FileSizeOnly)) continue;
            await Exercise(roots[from], roots[to], mode, multipart, outcome);
            Console.WriteLine($"PASS {from}->{to} {mode} multipart={multipart} {outcome}");
            passed++;
        }
        Console.WriteLine($"Volume pair passed {passed} tests.");
        return 0;
    }

    private static async Task Exercise(string from, string to, CrossVolumeVerificationMode mode,
        bool multipart, Outcome outcome)
    {
        using var source = new TestWorkspace("volume-source", from);
        using var target = new TestWorkspace("volume-target", to);
        var videos = new List<string>();
        var bytes = new byte[5 * 1024 * 1024 + 17];
        for (int i = 1; i <= (multipart ? 2 : 1); i++)
        {
            new Random(432 + i).NextBytes(bytes);
            videos.Add(source.WriteFile(multipart ? $"TEST-101-CD{i}.mp4" : "TEST-101.mp4", bytes));
        }
        var hashes = videos.Select(AssertEx.Sha256).ToArray();
        var movie = new MovieMetadata
        {
            Id = "TEST-101", Title = "Synthetic transaction", CoverUrl = "https://images.invalid/cover.jpg",
            ScreenshotUrls = ["https://images.invalid/still.jpg"]
        };
        SavePlan Plan() => FileOrganizationService.BuildPlan(videos, movie, new(true, true, true, true, false, false),
            new(OrganizationTargetMode.CustomRootNumberFolder, true, target.Root, mode));
        var nfo = Plan().Changes.Single(c => c.DestinationPath.EndsWith(".nfo")).DestinationPath;
        const string before = "<movie><title>Previous title</title></movie>";
        bool overwrite = outcome != Outcome.Save || multipart;
        if (overwrite)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(nfo)!);
            File.WriteAllText(nfo, before);
        }
        var plan = Plan();
        AssertEx.Equal(from != to, plan.RequiresVerifiedVideoCopy);
        AssertEx.False(plan.HasBlockingConflicts, "Unexpected preview conflict.");
        AssertEx.Equal(overwrite, plan.OverwriteConflicts.Contains(nfo));
        using var http = new HttpClient(new StaticImageHandler(TestImageFactory.CreateJpeg()));
        using var output = new OutputService(WindowsArtworkImageProcessor.Instance, http);
        var service = new FileOrganizationService(output);
        var last = plan.VideoTransfers.Last().TargetPath;
        string? changed = null;
        long verifiedBytes = 0;
        var progress = new InlineProgress<FileTransactionProgress>(p =>
        {
            if (p.Stage == FileTransactionStage.VerifyingSource) verifiedBytes += p.BytesAdvanced;
            if (outcome == Outcome.Rollback && p.Stage == FileTransactionStage.Completed)
                throw new IOException("Injected final progress failure");
            if (outcome != Outcome.ExternalEdit || p.Stage != FileTransactionStage.RetiringSource) return;
            var time = File.GetLastWriteTimeUtc(last);
            bytes[0] ^= 255;
            File.WriteAllBytes(last, bytes);
            File.SetLastWriteTimeUtc(last, time);
            changed = AssertEx.Sha256(last);
        });
        Task<OrganizedSaveResult> Save() => service.ExecuteAsync(plan, movie, overwrite, default, progress);
        if (outcome == Outcome.ReplacedAfterPreview)
        {
            var path = videos[^1];
            var created = File.GetCreationTimeUtc(path);
            var written = File.GetLastWriteTimeUtc(path);
            File.Move(path, path + ".original");
            bytes[bytes.Length / 2] ^= 255;
            File.WriteAllBytes(path, bytes);
            File.SetCreationTimeUtc(path, created);
            File.SetLastWriteTimeUtc(path, written);
            await AssertEx.ThrowsAsync<PreviewFileChangedException>(Save, "Replacement matched the reviewed movie.");
            AssertEx.Equal(hashes[^1], AssertEx.Sha256(path + ".original"));
            AssertEx.True(bytes.SequenceEqual(File.ReadAllBytes(path)), "Replacement was moved or modified.");
            if (multipart) AssertEx.Equal(hashes[0], AssertEx.Sha256(videos[0]));
            foreach (var transfer in plan.VideoTransfers) AssertEx.FileDoesNotExist(transfer.TargetPath);
            AssertEx.Equal(before, File.ReadAllText(nfo));
        }
        else if (outcome == Outcome.Save)
        {
            var saved = await Save();
            AssertEx.Equal(from != to && mode == CrossVolumeVerificationMode.FullSha256
                ? 2L * bytes.Length * videos.Count : 0L, verifiedBytes);
            AssertEx.True(saved.VideoPaths.Select(AssertEx.Sha256).SequenceEqual(hashes), "Output bytes changed.");
            AssertEx.True(!videos.Any(File.Exists) && saved.CleanupIssues.Count == 0, "Incomplete retirement.");
            AssertEx.True(File.ReadAllText(nfo).Contains(movie.Title), "NFO was not updated.");
            AssertEx.FileExists(saved.Outputs.PosterPath!);
            AssertEx.FileExists(saved.Outputs.FanartPath!);
            AssertEx.FileExists(saved.Outputs.ExtrafanartPaths.Single());
        }
        else
        {
            var error = await AssertEx.ThrowsAsync<IOException>(Save, "Expected interrupted transfer.");
            AssertEx.True(videos.Select(AssertEx.Sha256).SequenceEqual(hashes), "Originals changed.");
            AssertEx.Equal(before, File.ReadAllText(nfo));
            if (outcome == Outcome.ExternalEdit)
            {
                AssertEx.True(error is FileRecoveryException e && e.RecoveryPaths.Any(Directory.Exists),
                    "Recovery evidence missing.");
                AssertEx.Equal(changed, AssertEx.Sha256(last));
                if (multipart) AssertEx.FileDoesNotExist(plan.VideoTransfers.First().TargetPath);
                return;
            }
            AssertEx.Equal("Injected final progress failure", error.Message);
            AssertEx.Equal(nfo, Directory.EnumerateFiles(plan.TargetDirectory, "*", SearchOption.AllDirectories).Single());
        }
        source.AssertNoTemporaryArtifacts();
        target.AssertNoTemporaryArtifacts();
    }
}
