using Whippoorwill.Windows.Overlay;

namespace Whippoorwill.Test.Core;

internal sealed class MemoryCursorPositionStore(CursorSnapshot? initial = null) : ICursorPositionStore
{
    public CursorSnapshot? Saved { get; private set; } = initial;

    public CursorSnapshot? Load()
    {
        return Saved;
    }

    public void Save(CursorSnapshot snapshot)
    {
        Saved = snapshot;
    }
}
