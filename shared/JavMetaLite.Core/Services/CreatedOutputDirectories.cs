using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace JavMetaLite.Core.Services;

// Only public directories created by this transaction are eligible for rollback.
// Private staging roots have a separate cleanup policy. Never scan a public tree
// for "probably ours" subdirectories.
internal sealed class CreatedOutputDirectories
{
    private readonly List<(string Path, NativeFileIdentity Identity, DateTime Created)> _created = [];

    internal void Ensure(string path)
    {
        FileSystemPathSemantics.ValidateCanonicalPath(path);
        if (Directory.Exists(path)) return;
        // Directory.CreateDirectory returns success for an existing directory.
        // Use a single-level exclusive create to distinguish a concurrent creator
        // and avoid recreating a lost custom root.
        var created = OperatingSystem.IsWindows()
            ? CreateDirectoryW(path, IntPtr.Zero)
            : Mkdir(path, 0x1ff) == 0; // 0777, reduced by umask
        if (!created)
        {
            var error = Marshal.GetLastPInvokeError();
            if (Directory.Exists(path)) return;
            throw new IOException("Cannot create output directory: " + path,
                new System.ComponentModel.Win32Exception(error));
        }
        if (Identity(path) is { } identity)
            _created.Add((path, identity, Directory.GetCreationTimeUtc(path)));
    }

    internal void Rollback()
    {
        for (int index = _created.Count - 1; index >= 0; index--)
        {
            var (path, identity, created) = _created[index];
            try
            {
                if (!Directory.Exists(path)) continue;
                FileSystemPathSemantics.ValidateCanonicalPath(path);
                if (Identity(path) != identity || Directory.GetCreationTimeUtc(path) != created ||
                    Directory.EnumerateFileSystemEntries(path).Any()) continue;
                Directory.Delete(path, recursive: false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Warning($"无法清理本次保存创建的空目录：{path}", error);
            }
        }
    }

    private static NativeFileIdentity? Identity(string path)
    {
        if (new DirectoryInfo(path).LinkTarget is not null) return null;
        if (OperatingSystem.IsMacOS())
        {
            var identity = MacFileIdentity.ReadDirectory(path);
            return new(identity.Device, identity.FileId);
        }
        if (!OperatingSystem.IsWindows()) return null;
        const uint backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        using var handle = CreateFileW(path, 0, FileShare.ReadWrite | FileShare.Delete,
            IntPtr.Zero, FileMode.Open, backupSemantics | openReparsePoint, IntPtr.Zero);
        return handle.IsInvalid ? null : NativeFileIdentity.ReadWindows(handle, path);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, IntPtr security);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode disposition, uint flags, IntPtr template);

    [DllImport("libc", EntryPoint = "mkdir", SetLastError = true)]
    private static extern int Mkdir([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);
}
