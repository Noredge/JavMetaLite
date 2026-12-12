using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using JavMetaLite.Core.Services;
using Microsoft.Win32.SafeHandles;

namespace JavMetaLite.App;

// The image shown in the viewer may have been resized or re-encoded. Bind
// deletion to the original bytes and the exact file used to make that preview.
internal sealed record ViewedArtworkFile(string Path, NativeFileIdentity Identity, long Length,
    DateTime LastWriteUtc, byte[] Sha256)
{
    internal enum Deletion { Deleted, Changed, Shared, Unavailable }

    internal static async Task<(byte[] Bytes, ViewedArtworkFile? File)> ReadAsync(string path, CancellationToken token)
    {
        using var pin = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var bytes = await ArtworkLocationHelper.ReadLocalImageAsync(path, WindowsArtworkImageProcessor.Instance, token)
            .ConfigureAwait(false);
        if (FileSystemPathSemantics.HasSymbolicLinkComponent(path)) return (bytes, null);
        return (bytes, new(path, NativeFileIdentity.ReadWindows(pin, path), bytes.LongLength,
            File.GetLastWriteTimeUtc(pin), SHA256.HashData(bytes)));
    }

    internal Deletion Delete(IReadOnlyList<string> movies, bool still)
    {
        if (movies.Count == 0 || !movies.All(File.Exists) || FileSystemPathSemantics.HasSymbolicLinkComponent(Path))
            return Deletion.Unavailable;
        var folder = System.IO.Path.GetDirectoryName(movies[0])!;
        var expectedDirectory = still ? System.IO.Path.Combine(folder, "extrafanart") : folder;
        if (!FileSystemPathSemantics.PathsEqual(System.IO.Path.GetDirectoryName(Path)!, expectedDirectory))
            return Deletion.Unavailable;

        // Deny writes and renames until the disposition is set on this very
        // handle. There is no second lookup by name and no unverified fallback.
        const uint readAndDelete = 0x80000000 | 0x00010000;
        const uint openReparsePoint = 0x00200000;
        using var handle = CreateFileW(Path, readAndDelete, FileShare.Read, IntPtr.Zero, FileMode.Open,
            openReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        if (NativeFileIdentity.ReadWindows(handle, Path) != Identity || RandomAccess.GetLength(handle) != Length ||
            File.GetLastWriteTimeUtc(handle) != LastWriteUtc) return Deletion.Changed;
        using var stream = new FileStream(handle, FileAccess.Read, 128 * 1024);
        if (!SHA256.HashData(stream).AsSpan().SequenceEqual(Sha256)) return Deletion.Changed;

        // Recheck after confirmation. A sibling movie may have arrived since
        // import, whether or not it appears in the application's queue.
        var stem = System.IO.Path.GetFileNameWithoutExtension(Path);
        var namedForMovie = stem.EndsWith("-poster", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith("-fanart", StringComparison.OrdinalIgnoreCase);
        if ((still || !namedForMovie) && Directory.EnumerateFiles(folder).Any(file =>
            VideoFileSupport.HasSupportedExtension(file) && !movies.Contains(file, StringComparer.OrdinalIgnoreCase)))
            return Deletion.Shared;
        const int fileDispositionInfo = 4;
        byte deleteFile = 1; // FILE_DISPOSITION_INFO contains one BOOLEAN.
        if (!SetFileInformationByHandle(handle, fileDispositionInfo, ref deleteFile, sizeof(byte)))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        return Deletion.Deleted;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, ref byte info, uint size);
}
