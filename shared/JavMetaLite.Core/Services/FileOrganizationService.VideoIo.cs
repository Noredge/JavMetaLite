using System.Buffers;
using System.Security.Cryptography;
using JavMetaLite.Core.Models;

namespace JavMetaLite.Core.Services;

public sealed partial class FileOrganizationService
{
    private const FileOptions VideoOptions = FileOptions.Asynchronous | FileOptions.SequentialScan;
    private const int VideoBlockSize = 1024 * 1024;

    private static FileStream OpenVideoForRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, VideoOptions);

    private static async Task<TransactionFileOwnership> StageVideoAsync(VideoFileTransfer transfer, string stagedPath,
        bool full, IProgress<FileTransactionProgress>? progress, CancellationToken token)
    {
        var sourcePath = transfer.SourcePath;
        Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
        TransactionFileOwnership original;
        await using (var input = OpenVideoForRead(sourcePath))
        await using (var output = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, VideoOptions))
        {
            transfer.VerifySource(input.SafeFileHandle);
            original = TransactionFileOwnership.Capture(sourcePath, sourcePath, Path.GetDirectoryName(sourcePath)!,
                previewSource: transfer.PreviewSource);
            progress?.Report(new FileTransactionProgress(FileTransactionStage.CopyingMovie,
                "正在复制影片到目标临时区…", 0, original.Length, stagedPath));
            using var hash = full ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
            await ProcessVideoAsync(input, output, hash, FileTransactionStage.CopyingMovie, stagedPath, progress, token);
            await output.FlushAsync(token);
            original.VerifyIdentityAndMetadata(sourcePath);
            if (hash is not null) original = original with { Sha256 = Convert.ToHexString(hash.GetHashAndReset()) };
        }

        var length = new FileInfo(stagedPath).Length;
        if (original.Length != length)
            throw new IOException($"目标影片大小检查失败；来源影片已保留，未提交目标文件。来源 {original.Length} 字节，目标 {length} 字节。");
        if (full)
        {
            progress?.Report(new FileTransactionProgress(FileTransactionStage.VerifyingMovie,
                "正在校验目标影片 SHA-256…", 0, length, stagedPath));
            var staged = await HashVideoAsync(stagedPath, progress, token, staged: true);
            if (!string.Equals(original.Sha256, staged, StringComparison.OrdinalIgnoreCase))
                throw new IOException("目标影片 SHA-256 校验失败；来源影片已保留，未提交目标文件。");
            AppLog.Info($"跨卷影片复制校验完成 bytes={length}");
        }
        else AppLog.Warning($"跨卷影片使用快速传输，跳过影片内容校验 bytes={length}");
        return original;
    }

    private static async Task<string> HashVideoAsync(string path, IProgress<FileTransactionProgress>? progress,
        CancellationToken token, bool staged)
    {
        await using var input = OpenVideoForRead(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await ProcessVideoAsync(input, null, hash,
            staged ? FileTransactionStage.VerifyingMovie : FileTransactionStage.VerifyingSource,
            staged ? path : null, progress, token);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // One read ahead, one optional write and one ordered SHA-256 stream. The
    // next read never reuses bytes still owned by the writer or hash function.
    private static async Task ProcessVideoAsync(FileStream input, FileStream? output, IncrementalHash? hash,
        FileTransactionStage stage, string? temporaryPath, IProgress<FileTransactionProgress>? progress,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var length = input.Length;
        var size = (int)Math.Clamp(length, 4096, VideoBlockSize);
        var rented = ArrayPool<byte>.Shared.Rent(size * 2);
        try
        {
            var current = rented.AsMemory(0, size);
            var next = rented.AsMemory(size, size);
            long processed = 0, reported = 0;
            int lastPercent = -1;
            var count = await input.ReadAsync(current, token).ConfigureAwait(false);
            while (count != 0)
            {
                token.ThrowIfCancellationRequested();
                var block = current[..count];
                var pendingRead = input.ReadAsync(next, token);
                try
                {
                    var pendingWrite = output is null ? ValueTask.CompletedTask : output.WriteAsync(block, token);
                    try { hash?.AppendData(block.Span); }
                    finally { await pendingWrite.ConfigureAwait(false); }
                    processed += count;
                    var percent = length <= 0 ? 100 : (int)(processed * 100d / length);
                    if (progress is not null && percent != lastPercent)
                    {
                        lastPercent = percent;
                        var message = stage switch
                        {
                            FileTransactionStage.CopyingMovie => $"正在复制影片到目标临时区… {percent}%",
                            FileTransactionStage.VerifyingMovie => $"正在校验目标影片 SHA-256… {percent}%",
                            _ => "正在复核来源与目标影片 SHA-256…"
                        };
                        progress.Report(new FileTransactionProgress(stage, message, processed, length, temporaryPath)
                            { BytesAdvanced = processed - reported });
                        reported = processed;
                    }
                }
                // Even cancellation, progress errors and failed writes must drain
                // outstanding I/O before the buffer can go back to the pool.
                finally { count = await pendingRead.ConfigureAwait(false); }
                (current, next) = (next, current);
            }
            token.ThrowIfCancellationRequested();
            if (processed != length) throw new IOException("Video length changed while reading: " + input.Name);
        }
        finally { ArrayPool<byte>.Shared.Return(rented, clearArray: true); }
    }
}
