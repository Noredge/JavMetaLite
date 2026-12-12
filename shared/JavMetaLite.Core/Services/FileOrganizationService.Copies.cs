using JavMetaLite.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace JavMetaLite.Core.Services;

public sealed partial class FileOrganizationService
{
    // Source retirement is a set operation. A good first CD cannot justify retiring
    // it if a later copy has disappeared, been edited, or been replaced.
    private sealed class CopiedVideoSet : IDisposable
    {
        private sealed class Part(TransactionFileOwnership source)
        {
            internal TransactionFileOwnership Source { get; } = source;
            internal SafeFileHandle? SourcePin { get; set; }
            internal TransactionFileOwnership? Target { get; set; }
            internal string? Backup { get; set; }
        }

        private readonly Dictionary<string, Part> _parts = new(FileSystemPathSemantics.PathComparer);
        private readonly List<IDisposable> _targets = [];

        internal void RecordSource(TransactionFileOwnership source) => _parts.Add(source.Path, new(source));
        internal string? HashOf(string path) => _parts[path].Source.Sha256;
        internal void RecordTarget(string sourcePath, TransactionFileOwnership target) => _parts[sourcePath].Target = target;

        internal async Task CheckBeforeRetirementAsync(IProgress<FileTransactionProgress>? progress, CancellationToken token)
        {
            foreach (var part in _parts.Values)
            {
                token.ThrowIfCancellationRequested();
                var target = part.Target ?? throw new IOException("Video copy was not committed.");
                if (OperatingSystem.IsWindows())
                {
                    // Keep the published name and its contents stable through source cleanup.
                    // The source must still permit our rename into the recovery directory.
                    _targets.Add(File.OpenHandle(target.Path, FileMode.Open, FileAccess.Read, FileShare.Read));
                    part.SourcePin = part.Source.PinForMove(part.Source.Path);
                }
                part.Source.VerifyIdentityAndMetadata(part.Source.Path);
                target.VerifyIdentityAndMetadata(target.Path);
                if (target.Length != part.Source.Length)
                    throw new IOException("Published video length changed: " + target.Path);
            }

            foreach (var part in _parts.Values)
            {
                if (part.Source.Sha256 is not { } hash) continue;
                await CheckPublishedPairAsync(part, hash, progress, token);
            }

            token.ThrowIfCancellationRequested();
            foreach (var part in _parts.Values)
            {
                part.Source.VerifyIdentityAndMetadata(part.Source.Path);
                part.Target!.VerifyIdentityAndMetadata(part.Target.Path);
            }
        }

        private static async Task CheckPublishedPairAsync(Part part, string hash,
            IProgress<FileTransactionProgress>? progress, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var updates = progress is null ? null : new PairProgress(progress, part.Source.Length);
            // Windows holds both files open against writes throughout this check.
            // Keep the original order on platforms without those sharing guarantees.
            if (!OperatingSystem.IsWindows() || part.Source.Length < 4 * 1024 * 1024)
            {
                await VerifyContent(part.Source.Path, token);
                await VerifyContent(part.Target!.Path, token);
                return;
            }

            // Cached FileStream reads can complete synchronously. Give the source
            // its own lane so hashing can overlap even when both devices are fast.
            // Never start another CD or rollback until BOTH streams are closed.
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
            await Task.WhenAll(Task.Run(() => CheckOneAsync(part.Source.Path), cancel.Token),
                CheckOneAsync(part.Target!.Path));

            async Task CheckOneAsync(string path)
            {
                try { await VerifyContent(path, cancel.Token); }
                catch { cancel.Cancel(); throw; }
            }

            async Task VerifyContent(string path, CancellationToken ct)
            {
                // Never register a public video as a temporary path in a recovery journal.
                var current = await HashVideoAsync(path, updates, ct, staged: false);
                if (!string.Equals(current, hash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Video contents changed after copying: " + path);
            }
        }

        // The Worker writes progress into a synchronous journal. Serialize the
        // observers and present one monotonic phase instead of alternating files.
        private sealed class PairProgress(IProgress<FileTransactionProgress> sink, long length)
            : IProgress<FileTransactionProgress>
        {
            private readonly object _gate = new();
            private long _processed;
            private long _reported;
            private int _percent = -1;

            public void Report(FileTransactionProgress value)
            {
                lock (_gate)
                {
                    _processed += value.BytesAdvanced;
                    var percent = length == 0 ? 100 : (int)(_processed * 50d / length);
                    if (percent == _percent) return;
                    _percent = percent;
                    sink.Report(new FileTransactionProgress(FileTransactionStage.VerifyingSource,
                        "正在复核来源与目标影片 SHA-256…", _processed, length * 2)
                        { BytesAdvanced = _processed - _reported });
                    _reported = _processed;
                }
            }
        }

        internal void RecordRetirement(string sourcePath, string backupPath)
        {
            var part = _parts[sourcePath];
            part.Backup = backupPath;
            // Verify what was actually moved, closing the window between check and rename.
            part.Source.VerifyMove(backupPath, part.SourcePin);
        }

        internal void CheckBeforeCleanup()
        {
            foreach (var part in _parts.Values)
            {
                part.Target!.VerifyIdentityAndMetadata(part.Target.Path);
                part.Source.VerifyIdentityAndMetadata(part.Backup ?? throw new IOException("Video recovery copy is missing."));
            }
            ReleaseSources();
        }

        public void Dispose()
        {
            ReleaseSources();
            foreach (var handle in _targets) handle.Dispose();
            _targets.Clear();
        }

        private void ReleaseSources()
        {
            foreach (var part in _parts.Values)
            {
                part.SourcePin?.Dispose();
                part.SourcePin = null;
            }
        }
    }
}
