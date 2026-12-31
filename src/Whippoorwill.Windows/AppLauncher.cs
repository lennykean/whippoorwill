using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Security;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Win32;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows;

internal sealed class AppLauncher(
    IWin32Platform win32,
    IWindowCatalog catalog,
    TimeProvider time,
    ITraceSink trace) : IAppLauncher
{
    private const string AppPathsSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";

    private const int MaxAncestors = 4;

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>GUI executables that can run arbitrary programs or scripts.</summary>
    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "conhost",
        "explorer",
        "git-bash",
        "hh",
        "javaw",
        "mintty",
        "mshta",
        "msiexec",
        "openconsole",
        "pcalua",
        "powershell_ise",
        "pyw",
        "regsvr32",
        "rundll32",
        "wezterm-gui",
        "windowsterminal",
        "wscript",
        "wslg",
        "wt"
    };

    public async ValueTask<LaunchedApp> LaunchAsync(
        string app,
        IReadOnlyList<string>? arguments,
        int waitForWindowMs,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = ResolveExecutablePath(app) ?? throw new ToolException(ToolErrors.AppNotFound);
        var program = Win32AppAlias.FindTarget(path) ?? path;
        if (RunsOthers(path) || RunsOthers(program) || !IsWindowsProgram(program))
        {
            throw new ToolException(
                ToolErrors.UnsupportedAction, "Console programs, shells and script hosts cannot be launched.");
        }

        var known = catalog.Enumerate().Select(open => open.Handle).ToHashSet();
        var previousForeground = win32.GetForegroundWindow();
        var pid = win32.StartProcessNoActivate(path, arguments) ?? throw new ToolException(ToolErrors.LaunchFailed);

        trace.Write("launch", 0, Path.GetFileNameWithoutExtension(path), pid);

        // Even a zero timeout needs one foreground check.
        WindowInfo? window;
        var foregroundChanged = false;
        var started = time.GetTimestamp();
        do
        {
            await Task.Delay(PollInterval, time, cancellationToken).ConfigureAwait(false);
            window = catalog.Enumerate().FirstOrDefault(IsFromTheApp);
            var current = win32.GetForegroundWindow();
            foregroundChanged |= current != 0 && current != previousForeground;
        }
        while (window is null &&
            time.GetElapsedTime(started).TotalMilliseconds < waitForWindowMs &&
            !HasProcessExited(pid));

        return new LaunchedApp(pid, path, window, foregroundChanged);

        // A launcher can delegate its window to a child process.
        bool IsFromTheApp(WindowInfo candidate)
        {
            return candidate.Title.Length > 0 && (candidate.ProcessId == pid ||
                (!known.Contains(candidate.Handle) && IsDescendant(candidate.ProcessId, pid)));
        }
    }

    internal static string? ResolveExecutablePath(string app)
    {
        var name = app.Trim();
        if (Path.IsPathRooted(name))
        {
            return FindLocalExecutable(name);
        }

        if (name.Length == 0 || name.AsSpan().ContainsAny('/', '\\', ':'))
        {
            return null;
        }

        var fileName = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : $"{name}.exe";
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator)
            .Prepend(Environment.GetFolderPath(Environment.SpecialFolder.Windows))
            .Prepend(Environment.SystemDirectory);
        return FindInAppPaths(Registry.CurrentUser, fileName) ??
            FindInAppPaths(Registry.LocalMachine, fileName) ??
            directories
                .Select(directory => FindLocalExecutable(Path.Combine(directory.Trim().Trim('"'), fileName)))
                .FirstOrDefault(path => path is not null);
    }

    private static bool RunsOthers(string path)
    {
        // The pythonw executable can include a version suffix.
        var name = Path.GetFileNameWithoutExtension(path);
        return Hosts.Contains(name) || name.StartsWith("pythonw", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads the PE subsystem to distinguish GUI executables from console programs.</summary>
    private static bool IsWindowsProgram(string path)
    {
        try
        {
            using var file = new PEReader(File.OpenRead(path));
            return file.PEHeaders.PEHeader?.Subsystem == Subsystem.WindowsGui;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    private static bool HasProcessExited(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return true;
        }
    }

    private static string? FindLocalExecutable(string path)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            return null;
        }

        // UNC and device paths share this prefix after normalization.
        var fullPath = Path.GetFullPath(path);
        var allowed = !fullPath.StartsWith(@"\\", StringComparison.Ordinal) &&
            Path.GetExtension(fullPath).Equals(".exe", StringComparison.OrdinalIgnoreCase);
        return allowed && File.Exists(fullPath) ? fullPath : null;
    }

    private static string? FindInAppPaths(RegistryKey root, string fileName)
    {
        try
        {
            using var key = root.OpenSubKey($"{AppPathsSubKey}{fileName}");
            return key?.GetValue(null) is string path ? FindLocalExecutable(path.Trim().Trim('"')) : null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private bool IsDescendant(int processId, int ancestor)
    {
        for (var level = 0; level < MaxAncestors && processId != 0; level++)
        {
            processId = win32.GetParentProcessId(processId);
            if (processId == ancestor)
            {
                return true;
            }
        }

        return false;
    }
}
