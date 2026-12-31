using System;
using System.Collections.Generic;
using System.Threading;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal sealed class PrivateClipboard(ISessionContext sessions) : TextClipboard
{
    private const int MaxSessions = 64;

    private readonly Lock _gate = new();
    private readonly OrderedDictionary<string, string> _texts = new(StringComparer.Ordinal);

    internal override bool IsSystem => false;

    protected override string? Load()
    {
        lock (_gate)
        {
            return _texts.GetValueOrDefault(sessions.CurrentSession);
        }
    }

    protected override void Save(string text)
    {
        lock (_gate)
        {
            _texts.SetNewest(sessions.CurrentSession, text, MaxSessions);
        }
    }
}
