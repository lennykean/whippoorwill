using System;

namespace Whippoorwill.Abstractions;

/// <summary>Carries the active agent session through asynchronous calls.</summary>
public interface ISessionContext
{
    /// <summary>Current session name, or an empty string for a call without a session.</summary>
    string CurrentSession { get; }

    /// <summary>Sets the session for the current async flow until the returned scope is disposed.</summary>
    IDisposable Enter(string session);
}
