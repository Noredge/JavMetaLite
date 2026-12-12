using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace JavMetaLite.Core.Services;

// A save may wait in a dialog or behind other movies in a batch. The copy
// checksum starts too late to identify the file that the user reviewed.
internal sealed record VideoSourceSnapshot(long Length, DateTime LastWriteUtc, DateTime CreatedUtc,
    NativeFileIdentity? Identity, long? ChangeTime, string? Sample)
{
    internal static VideoSourceSnapshot Capture(string path)
    {
        using var handle = Open(path);
        return Read(path, handle, NeedsSample(path));
    }

    internal void Verify(string path, SafeFileHandle? pin = null)
    {
        using var handle = pin is null ? Open(path) : null;
        if (Read(path, pin ?? handle!, Sample is not null) != this)
            throw new PreviewFileChangedException(path, "Source movie changed after preview");
    }

    private static SafeFileHandle Open(string path)
    {
        FileSystemPathSemantics.ValidateCanonicalPath(path);
        if (new FileInfo(path).LinkTarget is not null)
            throw new PreviewFileChangedException(path, "Source movie is a link");
        return File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static VideoSourceSnapshot Read(string path, SafeFileHandle handle, bool sample)
    {
        NativeFileIdentity? identity = null;
        long length;
        if (OperatingSystem.IsWindows())
        {
            identity = NativeFileIdentity.ReadWindows(handle, path, out length);
            // NTFS records a separate change time even when an editor restores
            // the original last-write time. Use both timestamps from one query.
            const int fileBasicInfo = 0;
            if (!sample && GetFileInformationByHandleEx(handle, fileBasicInfo, out var info, Marshal.SizeOf<BasicInfo>())
                && info.ChangeTime != 0)
                return new(length, DateTime.FromFileTimeUtc(info.LastWriteTime),
                    DateTime.FromFileTimeUtc(info.CreationTime), identity, info.ChangeTime, null);
            sample = true;
        }
        else length = RandomAccess.GetLength(handle);
        if (OperatingSystem.IsMacOS())
        {
            if (!MacFileIdentity.TryRead(handle, out var value, out var error))
                throw new IOException("Cannot identify source movie: " + path, error);
            identity = new(value.Device, value.FileId);
        }
        return new(length, File.GetLastWriteTimeUtc(handle), File.GetCreationTimeUtc(handle),
            identity, null, sample ? SampleContent(handle, length) : null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        internal long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
        internal uint FileAttributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
        out BasicInfo info, int length);

    private static bool NeedsSample(string path)
    {
        if (OperatingSystem.IsMacOS()) return false;
        if (!OperatingSystem.IsWindows()) return true;
        try
        {
            var root = Path.GetPathRoot(path)!;
            return root.StartsWith(@"\\", StringComparison.Ordinal) ||
                !string.Equals(new DriveInfo(root).DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }

    // exFAT may reuse a directory entry (including its ID) on replacement.
    // Limit this additional preview check to 12 KiB even for multi-GiB movies.
    // Full transfer verification still hashes every byte of both files.
    private static string SampleContent(SafeFileHandle handle, long length)
    {
        const int block = 4096;
        Span<byte> buffer = stackalloc byte[block];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (length <= 3 * block)
        {
            for (long offset = 0; offset < length; offset += block)
                Append(handle, offset, buffer[..(int)Math.Min(length - offset, block)], hash);
        }
        else
        {
            Append(handle, 0, buffer, hash);
            Append(handle, (length - block) / 2, buffer, hash);
            Append(handle, length - block, buffer, hash);
        }
        return Convert.ToHexString(hash.GetHashAndReset());

        static void Append(SafeFileHandle file, long offset, Span<byte> bytes, IncrementalHash hash)
        {
            while (!bytes.IsEmpty)
            {
                var n = RandomAccess.Read(file, bytes, offset);
                if (n == 0) throw new EndOfStreamException("Movie changed while reading its preview.");
                hash.AppendData(bytes[..n]);
                bytes = bytes[n..];
                offset += n;
            }
        }
    }
}
