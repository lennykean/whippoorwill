using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

/// <summary>Simulates cross-process input counts without updating the desktop's shared counters.</summary>
internal sealed class FakeInputShare : IInputShare
{
    private readonly ConcurrentDictionary<nint, int> _counts = [];

    public ValueTask<IDisposable> EnterAsync(nint window, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(Mock.Of<IDisposable>());
    }

    public int Count(nint window)
    {
        return _counts.GetValueOrDefault(window);
    }

    public int Add(nint window)
    {
        return _counts.AddOrUpdate(window, 1, (_, count) => count + 1);
    }
}
