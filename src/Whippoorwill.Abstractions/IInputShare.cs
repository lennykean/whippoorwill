using System;
using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Coordinates window input and observation lifetimes across Whippoorwill processes.</summary>
public interface IInputShare
{
    /// <summary>Acquires an exclusive turn for the window. Dispose the turn after recording input.</summary>
    /// <exception cref="ToolException">Coordination failed. The caller must send no input.</exception>
    ValueTask<IDisposable> EnterAsync(nint window, CancellationToken cancellationToken);

    /// <summary>Reads the observation version. Different windows may share a version.</summary>
    int Count(nint window);

    /// <summary>Advances the version after completed or partial input and returns its new value.</summary>
    int Add(nint window);
}
