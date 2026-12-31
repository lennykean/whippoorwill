using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.App;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class WhippoorwillEnvironmentTests
{
    private readonly Dictionary<string, string> _variables = [];
    private WhippoorwillOptions _options = null!;
    private string _path = null!;

    [SetUp]
    public void SetUp()
    {
        _variables.Clear();
        _options = new WhippoorwillOptions();
        _path = Path.Combine(Path.GetTempPath(), $"whip-config-{Guid.NewGuid():N}.json");
    }

    [TearDown]
    public void TearDown()
    {
        File.Delete(_path);
    }

    [Test]
    public void Configure_ReadsTheConfigFile()
    {
        Configure(
            """
            {
              "traceDirectory": "C:\\traces",
              "screenshot": { "maxDimension": 1280 },
              "cursor": { "speed": 1.5, "idleHideMs": 15000, "showLabel": true }
            }
            """);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_options.TraceDirectory, Is.EqualTo("C:\\traces"));
        Assert.That(_options.MaxImageDimension, Is.EqualTo(1280));
        Assert.That(_options.Cursor.Speed, Is.EqualTo(1.5));
        Assert.That(_options.Cursor.IdleHideMs, Is.EqualTo(15000));
        Assert.That(_options.Cursor.ShowLabel, Is.True);
    }

    [Test]
    public void Configure_ReadsEnvironmentVariables()
    {
        _variables["WHIPPOORWILL_TRACE_DIR"] = "C:\\traces";
        _variables["WHIPPOORWILL_MAX_IMAGE_DIMENSION"] = "1280";
        _variables["WHIPPOORWILL_CURSOR_SPEED"] = "1.5";
        _variables["WHIPPOORWILL_CURSOR_IDLE_HIDE_MS"] = "15000";
        _variables["WHIPPOORWILL_CURSOR_LABEL"] = "1";
        Configure();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_options.TraceDirectory, Is.EqualTo("C:\\traces"));
        Assert.That(_options.MaxImageDimension, Is.EqualTo(1280));
        Assert.That(_options.Cursor.Speed, Is.EqualTo(1.5));
        Assert.That(_options.Cursor.IdleHideMs, Is.EqualTo(15000));
        Assert.That(_options.Cursor.ShowLabel, Is.True);
    }

    [Test]
    public void Configure_PrefersEnvironmentVariablesOverTheFile()
    {
        _variables["WHIPPOORWILL_TRACE_DIR"] = "Variable";
        _variables["WHIPPOORWILL_CURSOR_SPEED"] = "fast";
        Configure("""{"traceDirectory":"File","cursor":{"speed":2}}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_options.TraceDirectory, Is.EqualTo("Variable"));
        Assert.That(_options.Cursor.Speed, Is.EqualTo(2));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("[]")]
    [TestCase("""{"cursor":{"idleHideMs":15000}""")]
    [TestCase("""{"cursor":5,"screenshot":[1]}""")]
    [TestCase("""{"cursor":{"speed":null,"idleHideMs":"soon","showLabel":[]}}""")]
    [TestCase("""{"cursor":{"speed":-1,"idleHideMs":0},"screenshot":{"maxDimension":"big"}}""")]
    public void Configure_KeepsTheDefaults_WhenTheFileHasNothingUsable(string? json)
    {
        Configure(json);

        var defaults = new WhippoorwillOptions();
        using var scope = Assert.EnterMultipleScope();
        Assert.That(_options.TraceDirectory, Is.Null);
        Assert.That(_options.MaxImageDimension, Is.EqualTo(defaults.MaxImageDimension));
        Assert.That(_options.Cursor.Speed, Is.EqualTo(defaults.Cursor.Speed));
        Assert.That(_options.Cursor.IdleHideMs, Is.EqualTo(defaults.Cursor.IdleHideMs));
        Assert.That(_options.Cursor.ShowLabel, Is.False);
    }

    [Test]
    public void Configure_KeepsTheDefaults_WhenTheFileIsLocked()
    {
        File.WriteAllText(_path, """{"cursor":{"idleHideMs":15000}}""");
        using var locked = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None);
        Configure();

        Assert.That(_options.Cursor.IdleHideMs, Is.EqualTo(20000));
    }

    [TestCase("""{"screenshot":{"maxDimension":null}}""", null)]
    [TestCase("""{"screenshot":{"maxDimension":0}}""", null)]
    [TestCase("""{"screenshot":{"maxDimension":-1}}""", null)]
    [TestCase("""{"screenshot":{"maxDimension":1}}""", 256)]
    [TestCase("""{"screenshot":{"maxDimension":99999}}""", 16384)]
    public void Configure_LimitsTheScreenshotSize(string json, int? expected)
    {
        Configure(json);

        Assert.That(_options.MaxImageDimension, Is.EqualTo(expected));
    }

    [TestCase("""{"cursor":{"speed":0.01,"idleHideMs":1}}""", 0.1, 500)]
    [TestCase("""{"cursor":{"speed":720,"idleHideMs":999999}}""", 10, 120000)]
    public void Configure_LimitsTheCursorTiming(string json, double speed, int idleHideMs)
    {
        Configure(json);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_options.Cursor.Speed, Is.EqualTo(speed));
        Assert.That(_options.Cursor.IdleHideMs, Is.EqualTo(idleHideMs));
    }

    private void Configure(string? json = null)
    {
        if (json is not null)
        {
            File.WriteAllText(_path, json);
        }

        WhippoorwillEnvironment.Configure(_options, _path, _variables.GetValueOrDefault);
    }
}
