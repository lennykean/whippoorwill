using System;
using System.Runtime.InteropServices;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace Whippoorwill.Win32;

/// <summary>Resolves Windows app execution aliases to their packaged executables.</summary>
internal static class Win32AppAlias
{
    private const uint Tag = 0x8000001B;
    private const int LongestAlias = 16 * 1024;
    private const int HeaderBytes = 12;

    internal static unsafe string? FindTarget(string path)
    {
        using var file = PInvoke.CreateFile(
            path,
            0,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
            null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT |
                FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS,
            null);
        var data = new byte[LongestAlias];
        uint length;
        fixed (byte* buffer = data)
        {
            if (file.IsInvalid || !PInvoke.DeviceIoControl(
                new HANDLE(file.DangerousGetHandle()),
                PInvoke.FSCTL_GET_REPARSE_POINT,
                null,
                0,
                buffer,
                LongestAlias,
                &length,
                null))
            {
                return null;
            }
        }

        // The alias contains consecutive null-terminated package, app and executable names.
        if (length <= HeaderBytes || BitConverter.ToUInt32(data) != Tag)
        {
            return null;
        }

        var names = MemoryMarshal.Cast<byte, char>(data.AsSpan(HeaderBytes, (int)length - HeaderBytes)).ToString();
        return names.Split('\0') is [_, _, var target, ..] ? target : null;
    }
}
