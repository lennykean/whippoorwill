using System;
using System.IO;
using System.Text.Json;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.App.Commands;

namespace Whippoorwill.Test.Core;

[TestFixture]
[NonParallelizable]
public sealed class CallCommandTests
{
    private string _file = null!;

    [SetUp]
    public void SetUp()
    {
        _file = Path.Combine(Path.GetTempPath(), $"whip-call-{Guid.NewGuid():N}");
    }

    [TearDown]
    public void TearDown()
    {
        File.Delete(_file);
    }

    [Test]
    public void Call_PrintsTheAnswer()
    {
        var result = Run("list_windows", "--args", """{"app":"no such app"}""");

        Assert.That(result, Is.EqualTo((0, "no windows", string.Empty)));
    }

    [Test]
    public void Call_ReadsTheArgumentsFromAFile()
    {
        File.WriteAllText(_file, """{"app":"no such app"}""");

        var result = Run("list_windows", "--args-file", _file);

        Assert.That(result, Is.EqualTo((0, "no windows", string.Empty)));
    }

    [TestCase("no_such_tool", "{}", "unknown_tool")]
    [TestCase("get_window_state", """{"window":0}""", "window_not_found: ")]
    [TestCase("list_windows", """{"ap":"x"}""", "invalid_arguments: ")]
    [TestCase("list_windows", "{", "Expected depth")]
    public void Call_SaysWhatIsWrong_AndFails(string tool, string arguments, string expected)
    {
        var (exitCode, output, error) = Run(tool, "--args", arguments);

        using var scope = Assert.EnterMultipleScope();
        Assert.That((exitCode, output), Is.EqualTo((1, string.Empty)));
        Assert.That(error, Does.StartWith(expected));
    }

    [Test]
    public void Call_Fails_WhenTheFileIsMissing()
    {
        var (exitCode, _, error) = Run("list_windows", "--args-file", _file);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(exitCode, Is.EqualTo(1));
        Assert.That(error, Does.Contain(_file));
    }

    [Test]
    [PrivateDesktop]
    public void Call_SavesThePicture()
    {
        using var desktop = new RealDesktop();
        var form = desktop.Show();
        var arguments = JsonSerializer.Serialize(new { window = form.Handle.ToInt64(), grid = 0, scale = 1 });

        var (exitCode, output, _) = Run("inspect_region", "--args", arguments, "--picture", _file);

        using var picture = SKBitmap.Decode(_file);
        using var scope = Assert.EnterMultipleScope();
        Assert.That(exitCode, Is.Zero);
        Assert.That(output, Does.StartWith("screenshot "));
        Assert.That((picture?.Width, picture?.Height), Is.EqualTo((320, 240)));
    }

    private static (int ExitCode, string Output, string Error) Run(params string[] arguments)
    {
        var (output, error) = (Console.Out, Console.Error);
        using var written = new StringWriter();
        using var failed = new StringWriter();
        try
        {
            Console.SetOut(written);
            Console.SetError(failed);
            var exitCode = new CallCommand().Parse(arguments).Invoke();
            return (exitCode, written.ToString().Trim(), failed.ToString().Trim());
        }
        finally
        {
            Console.SetOut(output);
            Console.SetError(error);
        }
    }
}
