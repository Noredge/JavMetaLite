using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace JavMetaLite.Core.Services;

// Discovery and transaction guards must agree about replacement at the same
// path. Keep platform-specific directory and file attribute reads separate.
internal readonly record struct NativeFileIdentity(uint Device, ulong FileId)
{
    internal static bool TryRead(string path, out NativeFileIdentity identity, out Exception? error)
    {
        if (!OperatingSystem.IsWindows())
        {
            var success = MacFileIdentity.TryRead(path, out var mac, out error);
            identity = new(mac.Device, mac.FileId);
            return success;
        }

        try
        {
            identity = ReadWindows(path);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            identity = default;
            error = exception;
            return false;
        }
    }

    private static NativeFileIdentity ReadWindows(string path)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return ReadWindows(handle, path);
    }

    internal static NativeFileIdentity ReadWindows(SafeFileHandle handle, string path) =>
        ReadWindows(handle, path, out _);

    internal static NativeFileIdentity ReadWindows(SafeFileHandle handle, string path, out long length)
    {
        if (!GetFileInformationByHandle(handle, out var value))
            throw new IOException("Cannot determine file identity: " + path,
                new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()));
        length = ((long)value.SizeHigh << 32) | value.SizeLow;
        return new(value.VolumeSerialNumber, ((ulong)value.FileIndexHigh << 32) | value.FileIndexLow);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleInformation
    {
        internal uint Attributes;
        internal uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        internal uint VolumeSerialNumber, SizeHigh, SizeLow, Links, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInformation information);
}
