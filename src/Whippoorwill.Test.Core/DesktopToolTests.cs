using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;
using Whippoorwill.Mcp;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class DesktopToolTests
{
    private static readonly JsonElement Schema = JsonElement.Parse("""{"type":"object","properties":{}}""");

    private readonly List<(string Session, string Arguments)> _calls = [];
    private SessionContext _context = null!;
    private AgentSessions _agents = null!;

    [SetUp]
    public void SetUp()
    {
        _calls.Clear();
        _context = new SessionContext();
        _agents = new AgentSessions(_context, Mock.Of<ICursorOverlay>());
    }

    [Test]
    public async Task InvokeAsync_RunsTheToolInTheSession()
    {
        _agents.Start("explorer");

        var result = await InvokeAsync("""{"x":1,"session":"explorer"}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result, Is.EqualTo((false, "sent")));
        Assert.That(_calls, Is.EqualTo(new[] { ("explorer", """{"x":1}""") }));
    }

    [Test]
    public async Task InvokeAsync_RunsTheToolWithoutASession_WhenNobodyStartedOne()
    {
        await InvokeAsync("""{"x":1}""").ConfigureAwait(false);

        Assert.That(_calls, Is.EqualTo(new[] { (string.Empty, """{"x":1}""") }));
    }

    [TestCase("""{"session":"planner"}""", ToolErrors.UnknownSession)]
    [TestCase("""{"session":7}""", ToolErrors.UnknownSession)]
    [TestCase("{}", ToolErrors.SessionRequired)]
    public async Task InvokeAsync_DoesNotRunTheTool_WhenTheSessionIsRefused(string arguments, string expected)
    {
        _agents.Start("explorer");

        var result = await InvokeAsync(arguments).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.IsError, Is.True);
        Assert.That(result.Text, Does.StartWith($"{expected}: ").And.Contain("start_session"));
        Assert.That(_calls, Is.Empty);
    }

    [TestCase("""{"app":"demo"}""")]
    [TestCase("""{"app":"demo","session":"not started yet"}""")]
    public async Task InvokeAsync_ListsWindowsWithoutASession(string arguments)
    {
        _agents.Start("explorer");

        await InvokeAsync(arguments, "list_windows").ConfigureAwait(false);

        Assert.That(_calls, Is.EqualTo(new[] { (string.Empty, """{"app":"demo"}""") }));
    }

    [TestCase("hover", true)]
    [TestCase("list_windows", false)]
    public void ProtocolTool_AsksForTheSession_OnlyWhereItMatters(string tool, bool expected)
    {
        var properties = CreateSubject(tool).ProtocolTool.InputSchema.GetProperty("properties");

        Assert.That(properties.TryGetProperty("session", out _), Is.EqualTo(expected));
    }

    private DesktopTool CreateSubject(string tool)
    {
        var engine = new Mock<IComputerUseEngine>();
        engine
            .Setup(x => x.ExecuteAsync(tool, It.IsAny<JsonElement>(), It.IsAny<CancellationToken>()))
            .Callback((string _, JsonElement arguments, CancellationToken _) =>
                _calls.Add((_context.CurrentSession, arguments.GetRawText())))
            .ReturnsAsync(new ToolResult("sent"));
        return new DesktopTool(new ToolDefinition(tool, "Test.", false, Schema)
        {
            NeedsSession = tool != "list_windows"
        }, engine.Object, _agents);
    }

    private async Task<(bool? IsError, string Text)> InvokeAsync(string arguments, string tool = "hover")
    {
        var parameters = new CallToolRequestParams
        {
            Name = tool,
            Arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(arguments)
        };
        var request = new RequestContext<CallToolRequestParams>(
            Mock.Of<McpServer>(),
            new JsonRpcRequest { Method = "tools/call" },
            parameters);
        var result = await CreateSubject(tool).InvokeAsync(request).ConfigureAwait(false);
        return (result.IsError, result.Content.OfType<TextContentBlock>().Single().Text);
    }
}
