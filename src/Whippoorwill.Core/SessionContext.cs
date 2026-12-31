using System;
using System.Threading;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal sealed class SessionContext : ISessionContext
{
    private readonly AsyncLocal<string?> _current = new();

    public string CurrentSession => _current.Value ?? string.Empty;

    public IDisposable Enter(string session)
    {
        var previous = _current.Value;
        _current.Value = session;
        return new Scope(_current, previous);
    }

    private sealed class Scope(AsyncLocal<string?> slot, string? previous) : IDisposable
    {
        public void Dispose()
        {
            slot.Value = previous;
        }
    }
}
