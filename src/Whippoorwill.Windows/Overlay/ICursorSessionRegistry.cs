namespace Whippoorwill.Windows.Overlay;

internal interface ICursorSessionRegistry
{
    ICursorSessionLease Acquire(string agentName, int preferredSlot);

    bool HasOtherProcess();
}
