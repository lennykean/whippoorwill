using System;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace Whippoorwill.Win32;

internal sealed class Win32InputCounts : IDisposable
{
    private const int Slots = 4096;
    private const int Size = Slots * sizeof(int);

    private readonly MemoryMappedFile _memory;
    private readonly MemoryMappedViewAccessor _view;

    internal Win32InputCounts(string scope)
    {
        _memory = MemoryMappedFile.CreateOrOpen($@"Local\Whippoorwill.Inputs{scope}", Size);
        try
        {
            _view = _memory.CreateViewAccessor(0, Size);
        }
        catch
        {
            _memory.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _view.Dispose();
        _memory.Dispose();
    }

    /// <summary>Accesses the shared version atomically because colliding windows hold different locks.</summary>
    internal unsafe int ReadOrIncrement(nint window, bool increment)
    {
        var index = (uint)window.GetHashCode() % Slots;
        var handle = _view.SafeMemoryMappedViewHandle;
        byte* start = null;
        handle.AcquirePointer(ref start);
        try
        {
            ref var count = ref ((int*)(start + _view.PointerOffset))[index];
            return increment ? Interlocked.Increment(ref count) : Volatile.Read(ref count);
        }
        finally
        {
            handle.ReleasePointer();
        }
    }
}
