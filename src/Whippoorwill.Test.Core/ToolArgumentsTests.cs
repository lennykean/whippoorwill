using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class ToolArgumentsTests
{
    private FakeDesktop _desktop = null!;

    [SetUp]
    public void SetUp()
    {
        _desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo"));
    }

    [TearDown]
    public void TearDown()
    {
        _desktop.Dispose();
    }

    [TestCase("click", "mouse_button", """{"enum":["left","right","middle"],"default":"left","type":"string"}""")]
    [TestCase("click", "click_count", """{"type":"integer","default":1,"minimum":1,"maximum":3}""")]
    [TestCase("click", "barrel_rolls", """{"type":"integer","minimum":0,"maximum":5}""")]
    [TestCase("click", "modifiers", """{"type":"array","items":{"enum":["ctrl","shift"],"type":"string"}}""")]
    [TestCase("click", "x", """{"type":"number"}""")]
    [TestCase("manage_window", "state", """{"enum":["restore","minimize","send_to_back","close"],"type":"string"}""")]
    [TestCase("wait_for", "include_screenshot", """{"type":"boolean"}""")]
    [TestCase("get_window_state", "include_screenshot", """{"type":"boolean","default":true}""")]
    public void Schema_DescribesAnArgument(string tool, string argument, string expected)
    {
        Assert.That(
            FindSchema(tool).GetProperty("properties").GetProperty(argument).GetRawText(), Is.EqualTo(expected));
    }

    [TestCase("set_value", "window,element_index,value")]
    [TestCase("scroll", "direction")]
    [TestCase("click", "")]
    public void Schema_ListsWhatIsRequired(string tool, string expected)
    {
        var required = FindSchema(tool).TryGetProperty("required", out var names)
            ? names.EnumerateArray().Select(name => name.GetString())
            : [];

        Assert.That(string.Join(',', required), Is.EqualTo(expected));
    }

    [TestCase("click", """{"widnow":1}""", "There is no argument widnow, only click_count, ")]
    [TestCase("list_windows", """{"unexpected":1}""", "There is no argument unexpected, only app.")]
    [TestCase("scroll", """{"window":10,"x":1,"y":2}""", "direction is missing.")]
    [TestCase("type_text", """{"text":null}""", "text does not fit {\"type\":\"string\"}.")]
    [TestCase("click", """{"window":"ten"}""", "window does not fit {\"type\":\"integer\"}.")]
    [TestCase("click", """{"mouse_button":"up"}""", "mouse_button does not fit {\"enum\":[\"left\",\"right\",\"mi")]
    [TestCase("click", """{"mouse_button":1}""", "mouse_button does not fit ")]
    [TestCase("click", """{"modifiers":["alt"]}""", "modifiers does not fit ")]
    [TestCase("inspect_region", """{"window":10,"region":{"x":1}}""", "region does not fit ")]
    [TestCase("click", """{"click_count":4}""", "The field click_count must be between 1 and 3.")]
    [TestCase("drag", """{"pixels_per_second":0}""", "The field pixels_per_second must be between 1 and 100000.")]
    [TestCase("barrel_roll", """{"count":6}""", "The field count must be between 1 and 5.")]
    [TestCase("batch", """{"steps":[]}""", "A batch has 1 to 20 steps.")]
    [TestCase("manage_window", """{"window":10}""", "Pass a state, bounds, or both.")]
    [TestCase("manage_window", """{"window":10,"state":"minimize","left":1}""", "Pass a state, bounds, or both.")]
    [TestCase("press_key", """{"key":"Enter"}""", "window is missing.")]
    [TestCase("get_window_state", "{}", "window is missing. Get its id from list_windows.")]
    [TestCase("click", """{"x":1,"y":2}""", "window is missing. Get its id from list_windows.")]
    public async Task Read_SaysWhatIsWrong(string tool, string arguments, string expected)
    {
        var result = await _desktop.CallAsync(tool, arguments).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.InvalidArguments));
        Assert.That(result.Text, Does.StartWith($"invalid_arguments: {expected}"));
    }

    [TestCase("""{"window":"10","x":"4","y":3.7}""")]
    [TestCase("""{"window":10,"x":4,"y":3,"modifiers":null,"cell":null}""")]
    public async Task Read_AcceptsNumbersInQuotes_AndNullForNothing(string arguments)
    {
        var result = await _desktop.CallAsync("click", arguments).ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("sent"));
    }

    private JsonElement FindSchema(string tool)
    {
        return _desktop.Get<IComputerUseEngine>().Tools.Single(definition => definition.Name == tool).InputSchema;
    }
}
