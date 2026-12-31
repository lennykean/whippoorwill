using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed class InputShare(TimeSpan timeout, string scope) : IInputShare, IDisposable
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(5);

    private readonly string _directory = Path.Combine(WhippoorwillPaths.AppDataDirectory, "turns");
    private readonly Lock _gate = new();
    private Win32InputCounts? _counts;

    public InputShare()
        : this(TimeSpan.FromMinutes(1), string.Empty)
    {
    }

    public void Dispose()
    {
        _counts?.Dispose();
    }

    public async ValueTask<IDisposable> EnterAsync(nint window, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Open the shared counter before dispatch so partial input can always invalidate observations.
        _ = GetCounts();
        var started = Stopwatch.GetTimestamp();
        var path = Path.Combine(_directory, $"{scope}{window}.lock");
        while (true)
        {
            try
            {
                Directory.CreateDirectory(_directory);

                // Windows closes the file handle if the process exits during a gesture.
                return new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 0,
                    FileOptions.DeleteOnClose);
            }
            catch (IOException e) when (e.HResult == SharingViolation)
            {
                if (Stopwatch.GetElapsedTime(started) >= timeout)
                {
                    throw new ToolException(
                        ToolErrors.InputUnavailable,
                        "Another session is using this window. No input was sent. Try again.");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ToolException(ToolErrors.InputUnavailable);
            }

            await Task.Delay(RetryInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    public int Count(nint window)
    {
        return GetCounts().ReadOrIncrement(window, increment: false);
    }

    public int Add(nint window)
    {
        return GetCounts().ReadOrIncrement(window, increment: true);
    }

    private Win32InputCounts GetCounts()
    {
        lock (_gate)
        {
            try
            {
                return _counts ??= new Win32InputCounts(scope);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ToolException(ToolErrors.InputUnavailable);
            }
        }
    }
}
