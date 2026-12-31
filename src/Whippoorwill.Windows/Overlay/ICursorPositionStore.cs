namespace Whippoorwill.Windows.Overlay;

internal interface ICursorPositionStore
{
    CursorSnapshot? Load();

    void Save(CursorSnapshot snapshot);
}
