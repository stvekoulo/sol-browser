using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Browser.Core;

/// <summary>
/// Active l'attribut clairsemé (NTFS sparse) sur un fichier partiel avant SetLength : évite le remplissage synchrone de
/// zéros lors des écritures parallèles loin dans le fichier, puis rétablit l'attribut normal une fois complet.
/// </summary>
public static class SparseFile
{
    public const long MinSize = 5L << 20;
    private const uint FsctlSetSparse = 0x000900C4;

    public static bool TrySetSparse(SafeFileHandle handle, bool sparse)
    {
        if (!OperatingSystem.IsWindows() || handle.IsInvalid || handle.IsClosed) return false;
        byte flag = sparse ? (byte)1 : (byte)0;
        try { return DeviceIoControl(handle, FsctlSetSparse, ref flag, 1, 0, 0, out _, 0); }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or ObjectDisposedException)
        { return false; }
    }

    public static bool IsSparse(string path)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return false;
        try { return (File.GetAttributes(path) & FileAttributes.SparseFile) != 0; }
        catch (IOException) { return false; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref byte lpInBuffer,
        uint nInBufferSize,
        nint lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        nint lpOverlapped);
}
