using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class StdioTests
{
    private CancellationTokenSource _timeout = null!;
    private McpClient _client = null!;
    private CallToolResult _session = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [Path.Combine(TestContext.CurrentContext.TestDirectory, "whip.dll"), "mcp"]
        });
        _client = await McpClient.CreateAsync(transport, cancellationToken: _timeout.Token).ConfigureAwait(false);
        _session = await CallAsync("start_session", new() { ["name"] = " tester " }).ConfigureAwait(false);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        await _client.DisposeAsync().ConfigureAwait(false);
        _timeout.Dispose();
    }

    [Test]
    public async Task ListTools_ReturnsEveryToolAsDefined()
    {
        using var desktop = new FakeDesktop();
        var expected = desktop.Get<IComputerUseEngine>().Tools
            .Select(tool => (tool.Name, tool.Description, (bool?)tool.ReadOnly, Format(tool.InputSchema)));

        var tools = await _client.ListToolsAsync(cancellationToken: _timeout.Token).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(tools[0].Name, Is.EqualTo("start_session"));
        Assert.That(
            tools.Skip(1).Select(tool => (
                tool.Name,
                tool.Description,
                tool.ProtocolTool.Annotations?.ReadOnlyHint,
                Format(RemoveSession(tool.JsonSchema)))),
            Is.EquivalentTo(expected));
    }

    [Test]
    public void StartSession_ReturnsTheName()
    {
        Assert.That(ReadText(_session), Is.EqualTo("session: tester"));
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase("a name with more than 32 characters")]
    public async Task StartSession_Fails_WhenTheNameIsUnusable(string name)
    {
        var result = await CallAsync("start_session", new() { ["name"] = name }).ConfigureAwait(false);

        Assert.That(ReadText(result), Is.EqualTo("invalid_arguments: Pass a name of 1 to 32 characters."));
    }

    [Test]
    public async Task CallTool_ReturnsTheAnswer()
    {
        var result = await CallAsync("list_windows", new() { ["app"] = "no such app" }).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.IsError, Is.Not.True);
        Assert.That(ReadText(result), Is.EqualTo("no windows"));
    }

    [Test]
    public async Task CallTool_SaysWhatIsWrong_WhenTheToolFails()
    {
        var arguments = new Dictionary<string, object?> { ["session"] = "tester", ["window"] = 0 };

        var result = await CallAsync("get_window_state", arguments).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.IsError, Is.True);
        Assert.That(ReadText(result), Does.StartWith("window_not_found: There is no such window"));
    }

    private static JsonElement RemoveSession(JsonElement schema)
    {
        var node = JsonObject.Create(schema)!;
        node["properties"]!.AsObject().Remove("session");
        return JsonSerializer.SerializeToElement(node);
    }

    private static string Format(JsonElement schema)
    {
        return JsonSerializer.Serialize(schema);
    }

    private static string ReadText(CallToolResult result)
    {
        return result.Content.OfType<TextContentBlock>().Single().Text;
    }

    private ValueTask<CallToolResult> CallAsync(string tool, Dictionary<string, object?> arguments)
    {
        return _client.CallToolAsync(tool, arguments, cancellationToken: _timeout.Token);
    }
}
