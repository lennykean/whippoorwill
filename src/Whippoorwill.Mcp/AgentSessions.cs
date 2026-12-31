using System;
using System.Collections.Generic;
using System.Threading;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Mcp;

/// <summary>Distinguishes agents sharing a client by the session name returned by start_session.</summary>
internal sealed class AgentSessions(ISessionContext context, ICursorOverlay cursor)
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    internal string Start(string name)
    {
        lock (_gate)
        {
            var unique = name;
            for (var number = 2; !_names.Add(unique); number++)
            {
                unique = $"{name} {number}";
            }

            return unique;
        }
    }

    internal IDisposable? Enter(string? name)
    {
        bool isAlone;
        lock (_gate)
        {
            if (name is not null)
            {
                return _names.Contains(name)
                    ? context.Enter(name)
                    : throw new ToolException(
                        ToolErrors.UnknownSession, "This session is not from start_session. Call it for a new one.");
            }

            isAlone = _names.Count == 0;
        }

        return isAlone && !cursor.IsDesktopShared()
            ? null
            : throw new ToolException(
                ToolErrors.SessionRequired,
                "Pass your session or call start_session to get one.");
    }
}
