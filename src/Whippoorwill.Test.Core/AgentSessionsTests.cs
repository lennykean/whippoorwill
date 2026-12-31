using System.Linq;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;
using Whippoorwill.Mcp;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class AgentSessionsTests
{
    private SessionContext _context = null!;
    private Mock<ICursorOverlay> _cursor = null!;
    private AgentSessions _subject = null!;

    [SetUp]
    public void SetUp()
    {
        _context = new SessionContext();
        _cursor = new Mock<ICursorOverlay>();
        _subject = new AgentSessions(_context, _cursor.Object);
    }

    [Test]
    public void Start_NumbersTheName_WhenItIsTaken()
    {
        var names = new[] { _subject.Start("explorer"), _subject.Start("explorer"), _subject.Start("explorer") };

        Assert.That(names, Is.EqualTo(new[] { "explorer", "explorer 2", "explorer 3" }));
    }

    [Test]
    public void Enter_RunsEveryAgentInItsOwnSession()
    {
        _subject.Start("first");
        _subject.Start("second");
        var sessions = new[] { ReadCurrent("first"), ReadCurrent("second"), _context.CurrentSession };

        Assert.That(sessions, Is.EqualTo(new[] { "first", "second", string.Empty }));
    }

    [TestCase(false, null)]
    [TestCase(true, ToolErrors.SessionRequired)]
    public void Enter_NeedsASession_OnlyWhenAnotherProcessShowsItsCursor(bool shared, string? expected)
    {
        _cursor.Setup(x => x.IsDesktopShared()).Returns(shared);
        var unnamed = FindError(null);
        var named = FindError(_subject.Start("explorer"));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(unnamed, Is.EqualTo(expected));
        Assert.That(named, Is.Null);
    }

    [Test]
    public void Enter_NeedsASession_WhenAnAgentHasStartedOne()
    {
        _subject.Start("explorer");

        Assert.That(FindError(null), Is.EqualTo(ToolErrors.SessionRequired));
    }

    [Test]
    public void Enter_RefusesANameThatWasNotStarted()
    {
        _subject.Start("explorer");

        Assert.That(
            new[] { "planner", string.Empty }.Select(FindError), Is.All.EqualTo(ToolErrors.UnknownSession));
    }

    private string ReadCurrent(string session)
    {
        using var scope = _subject.Enter(session);
        return _context.CurrentSession;
    }

    private string? FindError(string? session)
    {
        try
        {
            _subject.Enter(session)?.Dispose();
            return null;
        }
        catch (ToolException e)
        {
            return e.Error;
        }
    }
}
