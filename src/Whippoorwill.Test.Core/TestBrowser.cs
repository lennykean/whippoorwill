using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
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
    /// <remarks>Waits for the first paint, because Chromium drops earlier input. A blank page never paints.</remarks>
    private const string Report =
        """
        <script>
        const read = x => `${x.id}[${x.value ?? x.textContent}]`;
        const report = () => document.title = 'Page ' + [...document.querySelectorAll('[id]')].map(read).join(' ') +
            ` focus[${document.activeElement.id}]`;
        setInterval(() => performance.getEntriesByType('paint').length > 0 && report(), 20);
        </script>
        """;

    /// <summary>Script that counts how often the page stopped drawing, such as when a window covers it.</summary>
    /// <remarks>
    /// The visibility events are not enough. A page inside of another page can stop without one. The limit is below the
    /// second between two timer ticks of a hidden page, so the next tick notices the stop.
    /// </remarks>
    internal const string StopWatch =
        """
        let stops = 0, asked = 0, isStopped = false;
        const hasStopped = () => {
            if (!performance.getEntriesByType('paint').length) return false;
            if (!asked) {
                asked = performance.now();
                requestAnimationFrame(() => setTimeout(() => [asked, isStopped] = [0, false], 100));
            }
            if (isStopped || performance.now() - asked < 900) return false;
            stops++;
            return isStopped = true;
        };
        """;

    /// <summary>Seeds the bookmarks bar, and address bar suggestions that are tall enough to cover a page's top.</summary>
    private static readonly string Bookmarks =
        """
        {"version":1,"roots":{
        "bookmark_bar":{"type":"folder","id":"1","name":"Bar","children":[
        {"type":"url","id":"4","name":"First bookmark","url":"about:blank"},
        {"type":"url","id":"5","name":"Second bookmark","url":"about:blank"},
        {"type":"url","id":"14","name":"Third bookmark","url":"about:blank"}]},
        "other":{"type":"folder","id":"2","name":"Other","children":[SHELVES]},
        "synced":{"type":"folder","id":"3","name":"Synced","children":[]}}}
        """.Replace("SHELVES", string.Join(',', Enumerable.Range(6, 8).Select(id =>
            $$"""{"type":"url","id":"{{id}}","name":"Shelf {{id}}","url":"http://localhost/shelf/{{id}}"}""")));

    /// <summary>Shows the bookmarks bar in every browser.</summary>
    private const string Preferences =
        """{"bookmark_bar":{"show_on_all_tabs":true},"vivaldi":{"bookmarks":{"bar":{"visible":true}}}}""";

    private static readonly TimeSpan StartTime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan EndTime = TimeSpan.FromSeconds(60);

    private readonly string _path;
    private readonly string _desktop;
    private readonly nint _job;
    private readonly bool _hasAppWindows;
    private readonly HttpListener _server;
    private readonly ConcurrentDictionary<string, string> _pages = [];
    private readonly ConcurrentDictionary<string, long> _requests = [];
    private readonly Queue<WindowInfo> _windows = new();

    /// <summary>Uses the installed browser with this program name. A build server must have it.</summary>
    internal TestBrowser(string desktop, string browser)
    {
        var path = AppLauncher.ResolveExecutablePath(browser);
        if (path is null)
        {
            var problem = $"{browser} is not installed";
            Assert.That(Environment.GetEnvironmentVariable("CI"), Is.Not.EqualTo("true"), problem);
            Assert.Ignore(problem);
        }

        _path = path;
        _hasAppWindows = browser != "opera";

        // The job closes the browser even if the test host exits unexpectedly.
        _desktop = desktop;
        Folder = Directory.CreateTempSubdirectory(FolderPrefix).FullName;
        _job = CreateJobObject(0, null);
        var limits = new JobLimits { Flags = KillsItsProcessesAtItsEnd };
        ThrowIfFailed(SetInformationJobObject(_job, ExtendedLimits, in limits, Marshal.SizeOf<JobLimits>()));
        var profile = Directory.CreateDirectory(Path.Combine(Folder, "profile", "Default")).FullName;
        File.WriteAllText(Path.Combine(profile, "Bookmarks"), Bookmarks);
        File.WriteAllText(Path.Combine(profile, "Preferences"), Preferences);
        _server = StartServer();
        new Thread(ServePages) { IsBackground = true }.Start();
    }

    internal string Folder { get; }

    internal bool UseDefaultRendering { get; init; }

    public void Dispose()
    {
        PrivateDesktopAttribute.Report("close the browser");
        CloseHandle(_job);
        _server.Close();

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

    /// <summary>Listens on a free port, because the HTTP server of Windows cannot choose one.</summary>
    private static HttpListener StartServer()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var server = new HttpListener { Prefixes = { $"http://localhost:{port}/" } };
        server.Start();
        return server;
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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(nint process, nint job, out bool result);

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
    /// <remarks>This does not count toward the time of the test, because a busy machine can start a browser slowly.</remarks>
    /// <param name="desktop">The private desktop running the tools.</param>
    /// <param name="body">The page body and scripts.</param>
    /// <param name="hasAddressBar">
    /// Use a standard browser window when true or an app window when false. Opera has only standard windows.
    /// </param>
    internal BrowserPage Open(RealDesktop desktop, string body, bool hasAddressBar)
    {
        PrivateDesktopAttribute.Report("open a page");
        return PrivateDesktopAttribute.RunUntimed(() => OpenPage(desktop, body, hasAddressBar));
    }

    private BrowserPage OpenPage(RealDesktop desktop, string body, bool hasAddressBar)
    {
        var name = $"{_pages.Count + 1}.html";
        _pages[$"/{name}"] = $"<!doctype html><meta charset=utf-8>{body}{Report}";
        var catalog = desktop.Get<IWindowCatalog>();
        var known = catalog.Enumerate().Select(window => window.Handle).ToHashSet();
        var address = _server.Prefixes.Single() + name;
        var started = Stopwatch.GetTimestamp();
        Start(hasAddressBar || !_hasAppWindows ? ["--new-window", address] : [$"--app={address}"]);
        for (; Stopwatch.GetElapsedTime(started) < StartTime; Thread.Sleep(20))
        {
            if (catalog.Enumerate().FirstOrDefault(IsOpened) is { } window)
            {
                _windows.Enqueue(window);
                return new BrowserPage(desktop, window.Handle);
            }
        }

        var request = _requests.TryGetValue($"/{name}", out var requested)
            ? $"asked for it after {Stopwatch.GetElapsedTime(started, requested).TotalSeconds:0.0} s"
            : "never asked for it";
        throw new TimeoutException(
            $"The browser did not show the page within {StartTime.TotalSeconds} seconds, and {request}.\n" +
            string.Join('\n', [.. DescribeWindows(desktop.Get<IWin32Platform>()), .. DescribeProcesses()]));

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

    private static IEnumerable<string> DescribeWindows(IWin32Platform win32)
    {
        return win32.EnumerateTopLevelWindows()
            .Where(window => win32.IsWindowVisible(window) || win32.GetWindowText(window).Length > 0)
            .Select(window =>
                $"window {win32.GetClassName(window)} \"{win32.GetWindowText(window)}\" of process " +
                $"{win32.GetWindowProcessId(window)}, {(win32.IsWindowVisible(window) ? "visible" : "hidden")}");
    }

    /// <summary>Lists only the processes of this browser, not those of the user or of another test.</summary>
    private List<string> DescribeProcesses()
    {
        var lines = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (IsProcessInJob(process.Handle, _job, out var isOurs) && isOurs)
                    {
                        var age = (DateTime.Now - process.StartTime).TotalSeconds;
                        var used = process.TotalProcessorTime.TotalSeconds;
                        lines.Add($"process {process.Id} {process.ProcessName}, {age:0.0} s old, {used:0.0} s of CPU");
                    }
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                }
            }
        }

        return lines.Count > 0 ? lines : ["The browser has no process."];
    }

    /// <summary>Serves the pages, because a page from a file can lack the suggestions of a datalist.</summary>
    private void ServePages()
    {
        while (_server.IsListening)
        {
            try
            {
                Answer(_server.GetContext());
            }
            catch (Exception e) when (e is HttpListenerException or InvalidOperationException)
            {
            }
        }
    }

    private void Answer(HttpListenerContext context)
    {
        using var response = context.Response;
        _requests.TryAdd(context.Request.Url!.AbsolutePath, Stopwatch.GetTimestamp());
        if (_pages.TryGetValue(context.Request.Url.AbsolutePath, out var page))
        {
            response.ContentType = "text/html";
            response.OutputStream.Write(Encoding.UTF8.GetBytes(page));
        }
        else
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
        }
    }

    /// <summary>Starts the browser or forwards a new page to the existing process.</summary>
    private void Start(string[] page)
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
            .. page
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
