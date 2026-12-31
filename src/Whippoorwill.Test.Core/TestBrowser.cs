using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows;

namespace Whippoorwill.Test.Core;

/// <summary>Runs Chromium with a disposable profile on the test desktop.</summary>
internal sealed class TestBrowser : IDisposable
{
    private const string FolderPrefix = "whippoorwill-browser-";
    private const int StartsSuspendedWithoutConsole = 0x08000004;
    private const int KillsItsProcessesAtItsEnd = 0x2000;
    private const int ExtendedLimits = 9;

    /// <summary>Reports live field values and focus in the title independently of the accessibility tree.</summary>
    private const string Report =
        """
        <script>
        const read = x => `${x.id}[${x.value ?? x.textContent}]`;
        setInterval(() => document.title = 'Page ' + [...document.querySelectorAll('[id]')].map(read).join(' ') +
            ` focus[${document.activeElement.id}]`, 20);
        </script>
        """;

    /// <summary>Seeds address bar suggestions that cover all but its left edge.</summary>
    private const string Bookmarks =
        """
        {"version":1,"roots":{
        "bookmark_bar":{"type":"folder","id":"1","name":"Bar","children":[
        {"type":"url","id":"4","name":"First bookmark","url":"about:blank"},
        {"type":"url","id":"5","name":"Second bookmark","url":"about:blank"}]},
        "other":{"type":"folder","id":"2","name":"Other","children":[]},
        "synced":{"type":"folder","id":"3","name":"Synced","children":[]}}}
        """;

    private static readonly TimeSpan StartTime = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan EndTime = TimeSpan.FromSeconds(60);

    private readonly string _path;
    private readonly string _desktop;
    private readonly nint _job;
    private readonly Queue<WindowInfo> _windows = new();
    private int _pages;

    /// <summary>Uses the requested installed browser or the default test browser.</summary>
    internal TestBrowser(string desktop, string? browser = null)
    {
        var path = browser is null
            ? AppLauncher.ResolveExecutablePath("msedge") ?? AppLauncher.ResolveExecutablePath("chrome")
            : AppLauncher.ResolveExecutablePath(browser);
        if (path is null)
        {
            Assert.Ignore(browser is null ? "neither Edge nor Chrome is installed" : $"{browser} is not installed");
        }

        _path = path;

        // The job closes the browser even if the test host exits unexpectedly.
        _desktop = desktop;
        Folder = Directory.CreateTempSubdirectory(FolderPrefix).FullName;
        _job = CreateJobObject(0, null);
        var limits = new JobLimits { Flags = KillsItsProcessesAtItsEnd };
        ThrowIfFailed(SetInformationJobObject(_job, ExtendedLimits, in limits, Marshal.SizeOf<JobLimits>()));
        var profile = Directory.CreateDirectory(Path.Combine(Folder, "profile", "Default")).FullName;
        File.WriteAllText(Path.Combine(profile, "Bookmarks"), Bookmarks);
        File.WriteAllText(Path.Combine(profile, "Preferences"), """{"bookmark_bar":{"show_on_all_tabs":true}}""");
    }

    internal string Folder { get; }

    internal bool UseDefaultRendering { get; init; }

    public void Dispose()
    {
        CloseHandle(_job);

        // Wait for browser processes to release the profile files.
        for (var started = Stopwatch.GetTimestamp(); Directory.Exists(Folder); Thread.Sleep(50))
        {
            try
            {
                Directory.Delete(Folder, recursive: true);
            }
            catch (Exception e) when (
                (e is IOException or UnauthorizedAccessException) && Stopwatch.GetElapsedTime(started) < EndTime)
            {
            }
        }
    }

    private static void ThrowIfFailed(bool succeeded)
    {
        if (!succeeded)
        {
            throw new Win32Exception();
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateJobObject(nint security, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int kind, in JobLimits limits, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string path,
        char[] commandLine,
        nint processSecurity,
        nint threadSecurity,
        bool inheritsHandles,
        int flags,
        nint environment,
        string? directory,
        in StartupInfo startup,
        out StartedProcess process);

    [DllImport("kernel32.dll")]
    private static extern int ResumeThread(nint thread);

    [DllImport("kernel32.dll")]
    private static extern int TerminateProcess(nint process, int exitCode);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    /// <summary>Opens the supplied HTML in a new window and waits for the page's first report.</summary>
    /// <param name="desktop">The private desktop running the tools.</param>
    /// <param name="body">The page body and scripts.</param>
    /// <param name="hasAddressBar">Use a standard browser window when true or an app window when false.</param>
    internal BrowserPage Open(RealDesktop desktop, string body, bool hasAddressBar)
    {
        var file = Path.Combine(Folder, $"{++_pages}.html");
        File.WriteAllText(file, $"<!doctype html><meta charset=utf-8>{body}{Report}");
        var catalog = desktop.Get<IWindowCatalog>();
        var known = catalog.Enumerate().Select(window => window.Handle).ToHashSet();
        var address = new Uri(file).AbsoluteUri;
        Start(hasAddressBar ? address : $"--app={address}");
        for (var started = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(started) < StartTime; Thread.Sleep(20))
        {
            if (catalog.Enumerate().FirstOrDefault(IsOpened) is { } window)
            {
                _windows.Enqueue(window);
                return new BrowserPage(desktop, window.Handle);
            }
        }

        throw new TimeoutException("The browser did not show the page.");

        bool IsOpened(WindowInfo window)
        {
            return !known.Contains(window.Handle) && window.Title.StartsWith("Page ", StringComparison.Ordinal);
        }
    }

    /// <summary>Keeps one page alive between tests and stops older pages' reporting timers.</summary>
    internal void CloseOldPages(RealDesktop desktop)
    {
        var win32 = desktop.Get<IWin32Platform>();
        while (_windows.Count > 1)
        {
            var window = _windows.Dequeue();
            if (win32.GetWindowProcessId(window.Handle) == window.ProcessId)
            {
                win32.PostClose(window.Handle);
            }
        }
    }

    /// <summary>Starts the browser or forwards a new page to the existing process.</summary>
    private void Start(string page)
    {
        string[] arguments =
        [
            _path,
            $"--user-data-dir={Path.Combine(Folder, "profile")}",
            "--lang=en-US",
            "--window-size=900,700",
            "--no-first-run",
            "--no-default-browser-check",
            "--disable-background-networking",
            "--disable-component-update",
            "--disable-default-apps",
            "--disable-extensions",
            .. UseDefaultRendering ? Array.Empty<string>() : new[]
            {
                "--disable-backgrounding-occluded-windows", "--disable-gpu", "--disable-renderer-backgrounding"
            },
            "--disable-sync",
            page
        ];
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = _desktop };
        var line = string.Join(' ', arguments.Select(argument => $"\"{argument}\"")).ToCharArray();
        ThrowIfFailed(CreateProcess(
            _path, [.. line, '\0'], 0, 0, false, StartsSuspendedWithoutConsole, 0, null, in startup, out var started));
        var isInJob = AssignProcessToJobObject(_job, started.Process);
        _ = isInJob ? ResumeThread(started.Thread) : TerminateProcess(started.Process, 1);
        CloseHandle(started.Thread);
        CloseHandle(started.Process);
        ThrowIfFailed(isInJob);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public long ProcessTime;
        public long JobTime;
        public int Flags;
        public nint MinimumWorkingSet;
        public nint MaximumWorkingSet;
        public int ActiveProcesses;
        public nint Affinity;
        public int PriorityClass;
        public int SchedulingClass;
        public long ReadOperations;
        public long WriteOperations;
        public long OtherOperations;
        public long ReadBytes;
        public long WrittenBytes;
        public long OtherBytes;
        public nint ProcessMemory;
        public nint JobMemory;
        public nint PeakProcessMemory;
        public nint PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int Columns;
        public int Rows;
        public int Fill;
        public int Flags;
        public short Show;
        public short ReservedSize;
        public nint ReservedData;
        public nint Input;
        public nint Output;
        public nint Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartedProcess
    {
        public nint Process;
        public nint Thread;
        public int ProcessId;
        public int ThreadId;
    }
}
