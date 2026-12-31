using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows.Diagnostics;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class JsonlTraceSinkTests
{
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"whip-trace-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public void Action_RecordsEverythingThatHappensUntilItEnds()
    {
        var win32 = new Mock<IWin32Platform>();
        win32.Setup(x => x.GetForegroundWindow()).Returns(200);
        win32.Setup(x => x.GetRootAncestor(It.IsAny<nint>())).Returns((nint window) => window);
        using var subject = CreateSubject(_directory, win32.Object);

        using (var action = subject.BeginAction("click", 100))
        {
            subject.Write("target", 100, value: 42);
            win32.Raise(x => x.MessageSending += null, (nint)101, 0x200);
            action.Complete("ok");
        }

        var path = Directory.GetFiles(_directory, "Whippoorwill-*.jsonl").Single();
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        var events = reader.ReadToEnd().TrimEnd().Split(Environment.NewLine)
            .Select(line => JsonNode.Parse(line)!)
            .ToList();

        // Timer samples can interleave with input events.
        var samples = events.RemoveAll(e => (string?)e["event"] == "foreground-sample");
        using var scope = Assert.EnterMultipleScope();
        Assert.That(samples, Is.EqualTo(1));
        Assert.That(
            events.Select(e => $"{e["event"]} {e["detail"]} {e["hwnd"]} {e["value"]}"),
            Is.EqualTo(new[] { "begin click 100 ", "target  100 42", "dispatch  101 512", "end ok 0 " }));
        Assert.That(events.Select(e => (string?)e["action"]).Distinct().Count(), Is.EqualTo(1));
        Assert.That(events.Select(e => (long)e["us"]!), Is.Ordered);
    }

    [Test]
    public void Write_StopsQuietly_WhenTheDirectoryCannotBeWritten()
    {
        var file = Path.Combine(_directory, "not-a-directory");
        File.WriteAllText(file, string.Empty);
        using var subject = CreateSubject(file, Mock.Of<IWin32Platform>());

        subject.Write("observed");
        using (subject.BeginAction("click", 100))
        {
            subject.Write("observed");
        }

        Assert.That(new FileInfo(file).Length, Is.Zero);
    }

    private static JsonlTraceSink CreateSubject(string directory, IWin32Platform win32)
    {
        return new JsonlTraceSink(
            win32,
            Options.Create(new WhippoorwillOptions { TraceDirectory = directory }),
            NullLogger<JsonlTraceSink>.Instance);
    }
}
