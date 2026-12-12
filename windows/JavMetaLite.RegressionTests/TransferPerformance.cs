using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;

namespace JavMetaLite.RegressionTests;

// Optional real-device benchmark. Source generation and the independent readback
// are outside the timed interval, and all writes use newly-created fixture roots.
internal static class TransferPerformance
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length is < 1 or > 4) throw new ArgumentException("Expected output directory, MiB per part, rounds, part count.");
        var folder = Path.GetFullPath(args[0]);
        var size = int.Parse(args.ElementAtOrDefault(1) ?? "256");
        var rounds = int.Parse(args.ElementAtOrDefault(2) ?? "3");
        var parts = int.Parse(args.ElementAtOrDefault(3) ?? "1");
        if (size is < 1 or > 1024 || rounds is < 1 or > 10 || parts is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(args));
        if (Directory.Exists(folder)) throw new IOException("Choose a fresh output folder.");
        if (string.Equals(Path.GetPathRoot(folder), Path.GetPathRoot(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Output and TEMP must be on different drives.");
        Directory.CreateDirectory(folder);
        AppLog.ConfigureDirectory(Path.Combine(folder, "logs"));
        var results = new List<object>();
        using var output = new OutputService(WindowsArtworkImageProcessor.Instance);
        var service = new FileOrganizationService(output);
        var block = new byte[1024 * 1024];
        using var process = Process.GetCurrentProcess();
        for (int round = 0; round <= rounds; round++)
        {
            var from = Directory.CreateTempSubdirectory("JavMetaLite-verify-");
            var to = Directory.CreateDirectory(Path.Combine(folder, "copy-" + Guid.NewGuid().ToString("N")));
            try
            {
                var hashes = new List<string>();
                var videos = new List<string>();
                int mib = round == 0 ? Math.Min(8, size) : size;
                for (int part = 1; part <= parts; part++)
                {
                    var path = Path.Combine(from.FullName, parts == 1 ? "TEST-101.mp4" : $"TEST-101-CD{part}.mp4");
                    videos.Add(path);
                    var random = new Random(344 + part);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    using var file = File.Create(path);
                    for (int i = 0; i < mib; i++)
                    {
                        random.NextBytes(block);
                        file.Write(block);
                        hash.AppendData(block);
                    }
                    hashes.Add(Convert.ToHexString(hash.GetHashAndReset()));
                }
                var metadata = new MovieMetadata { Id = "TEST-101", Title = "Synthetic transfer" };
                var plan = FileOrganizationService.BuildPlan(videos, metadata,
                    new SaveOptions(true, false, false, false, false, false),
                    new OrganizationOptions(OrganizationTargetMode.CustomRootNumberFolder, true, to.FullName));
                if (!plan.RequiresVerifiedVideoCopy || plan.HasBlockingConflicts ||
                    plan.OrganizationOptions.CrossVolumeVerification != CrossVolumeVerificationMode.FullSha256)
                    throw new InvalidOperationException("The transfer did not select real verified copy.");
                long advanced = 0;
                var clock = new Stopwatch();
                double copy = 0, staged = 0, final = 0, other = 0, last = 0;
                var previous = FileTransactionStage.Preparing;
                var published = false;
                var progress = new InlineProgress<FileTransactionProgress>(p =>
                {
                    var now = clock.Elapsed.TotalMilliseconds;
                    switch (previous)
                    {
                        case FileTransactionStage.CopyingMovie: copy += now - last; break;
                        case FileTransactionStage.VerifyingMovie when !published: staged += now - last; break;
                        case FileTransactionStage.VerifyingMovie:
                        case FileTransactionStage.RetiringSource:
                        case FileTransactionStage.VerifyingSource: final += now - last; break;
                        default: other += now - last; break;
                    }
                    if (p.Stage == FileTransactionStage.RetiringSource) published = true;
                    previous = p.Stage;
                    advanced += p.BytesAdvanced;
                    last = now;
                });
                var cpu = process.TotalProcessorTime;
                var allocated = GC.GetTotalAllocatedBytes(precise: true);
                clock.Start();
                var result = await service.ExecuteAsync(plan, metadata, false, default, progress);
                clock.Stop();
                allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
                cpu = process.TotalProcessorTime - cpu;
                if (advanced != 4L * parts * mib * block.Length || videos.Any(File.Exists) ||
                    result.CleanupIssues.Count > 0 || result.VideoPaths.Count != parts)
                    throw new IOException("Incomplete copy, progress mismatch, or cleanup warning.");
                for (int i = 0; i < parts; i++)
                {
                    using var file = File.OpenRead(result.VideoPaths[i]);
                    if (Convert.ToHexString(SHA256.HashData(file)) != hashes[i])
                        throw new IOException("Output did not match synthetic input.");
                }
                var row = new { round, warmup = round == 0, parts, mib, elapsedMs = clock.Elapsed.TotalMilliseconds,
                    copyMs = copy, stagedMs = staged, finalMs = final, otherMs = other + clock.Elapsed.TotalMilliseconds - last,
                    allocated, cpuMs = cpu.TotalMilliseconds, reportedBytes = advanced };
                Console.WriteLine(JsonSerializer.Serialize(row));
                results.Add(row);
            }
            finally
            {
                from.Delete(true);
                to.Delete(true);
            }
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "transfers.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
