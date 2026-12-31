using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using NUnit.Framework;

using Whippoorwill.Windows.Overlay;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class FileCursorSessionRegistryTests
{
    private string _directory = null!;
    private FileCursorSessionRegistry _subject = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"whip-sessions-{Guid.NewGuid():N}");
        _subject = new FileCursorSessionRegistry(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Test]
    public async Task Acquire_AssignsDistinctSlots_WhenCalledConcurrently()
    {
        var tasks = Enumerable.Range(0, 4).Select(i => Task.Run(() => _subject.Acquire($"agent-{i}", 0)));
        var leases = await Task.WhenAll(tasks).ConfigureAwait(false);
        var slots = leases.Select(lease => lease.Slot).ToList();
        foreach (var lease in leases)
        {
            lease.Dispose();
        }

        Assert.That(slots, Is.EquivalentTo(new[] { 0, 1, 2, 3 }));
    }

    [Test]
    public void Acquire_ReturnsThePreferredSlot_UnlessItIsTaken()
    {
        using var preferred = _subject.Acquire("first", 3);
        using var other = _subject.Acquire("second", 3);

        Assert.That(new[] { preferred.Slot, other.Slot }, Is.EqualTo(new[] { 3, 0 }));
    }

    [Test]
    public void ReadBadge_TellsBirdsApart_WhenSeveralAreVisible()
    {
        using var first = _subject.Acquire("explorer", 0);
        var alone = first.ReadBadge();
        string?[] together;
        using (var second = _subject.Acquire("explorer 2", 0))
        using (var third = _subject.Acquire("explorer", 0))
        {
            together = [first.ReadBadge(), second.ReadBadge(), third.ReadBadge()];
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(alone, Is.Null);
        Assert.That(together, Is.EqualTo(new[] { "explorer (1)", "explorer 2", "explorer (2)" }));
        Assert.That(first.ReadBadge(), Is.Null);
    }

    [TestCase(4, true)]
    [TestCase(int.MaxValue, false)]
    public void HasOtherProcess_CountsOnlyRunningProcesses(int processId, bool expected)
    {
        using var own = _subject.Acquire("explorer", 0);
        var alone = _subject.HasOtherProcess();
        File.WriteAllText(
            Path.Combine(_directory, "slot-1.lock"),
            $$"""{"Slot":1,"AgentName":"planner","ProcessId":{{processId}}}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(alone, Is.False);
        Assert.That(_subject.HasOtherProcess(), Is.EqualTo(expected));
    }
}
