using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

internal sealed class NullTraceSink : ITraceSink
{
    public ITraceActionScope BeginAction(string tool, nint window)
    {
        return NoopScope.Instance;
    }

    public void Write(string name, nint hwnd = 0, string? detail = null, int? value = null)
    {
    }

    private sealed class NoopScope : ITraceActionScope
    {
        internal static readonly NoopScope Instance = new();

        public void Complete(string status)
        {
        }

        public void Dispose()
        {
        }
    }
}
