using System;

using Windows.Win32.System.Com;

namespace Whippoorwill.Win32;

/// <summary>Releases an owned COM reference at the end of its scope.</summary>
internal unsafe ref struct ComScope<T>(T* value) : IDisposable
    where T : unmanaged
{
    internal readonly T* Value => value;

    public readonly void Dispose()
    {
        if (value is not null)
        {
            ((IUnknown*)value)->Release();
        }
    }
}
