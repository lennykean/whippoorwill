using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class FieldInputTests
{
    private FakeDesktop _desktop = null!;
    private Mock<IKeyboardDispatcher> _keyboard = null!;

    [SetUp]
    public void SetUp()
    {
        _desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo"));
        _keyboard = Mock.Get(_desktop.Get<IKeyboardDispatcher>());
        _keyboard
            .Setup(x => x.TypeTextAsync(It.IsAny<TextTarget>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((TextTarget target, string _, CancellationToken _) =>
                ValueTask.FromResult<TextTarget?>(target));
        _keyboard
            .Setup(x => x.PressKeyAsync(It.IsAny<TextTarget>(), "Tab", It.IsAny<CancellationToken>()))
            .Returns((TextTarget target, string _, CancellationToken _) =>
                ValueTask.FromResult<TextTarget?>(target with { MayHaveMoved = true }));
        _desktop.Get<FrameStore>().Store(_desktop.Windows[0], [CreateField(1, 0), CreateField(2, 20)], null, 0);
    }

    [TearDown]
    public void TearDown()
    {
        _desktop.Dispose();
    }

    [Test]
    public async Task TypeText_KeepsASelection_WhenOnlyThePictureIdentifiesTheWindow()
    {
        await _desktop.CallAsync("click", """{"window":10,"x":5,"y":4,"click_count":3}""").ConfigureAwait(false);
        var frames = _desktop.Get<FrameStore>();
        var window = _desktop.Windows[0];
        var frame = frames.Store(window, [], null, _desktop.Get<InputGate>().Count(window.Handle));
        var id = frames.AddPicture(frame, new RegionView(window.Area, 0, 1));
        var result = await _desktop.CallAsync(
            "type_text", $$"""{"screenshot_id":"{{id}}","x":5,"y":4,"text":"ok"}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.Null);
        Assert.That(_desktop.Clicks, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task TypeText_NeedsAClick_WhenNoFieldIsNamed()
    {
        var before = await TypeAsync("{}").ConfigureAwait(false);
        await _desktop.CallAsync("click", """{"window":10,"x":3,"y":3}""").ConfigureAwait(false);
        var after = await TypeAsync("{}").ConfigureAwait(false);

        Assert.That(new[] { before.Error, after.Error }, Is.EqualTo(new[] { ToolErrors.ClickRequired, null }));
    }

    [Test]
    public async Task TypeText_ClicksTheFieldFirst_ButOnlyIfItIsAnotherOne()
    {
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);
        await TypeAsync("""{"element_index":2}""").ConfigureAwait(false);
        await TypeAsync("""{"x":3,"y":3}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_desktop.Clicks.Select(click => click.Point.X), Is.EqualTo(new[] { 5, 25, 3 }));
        _keyboard.Verify(
            x => x.TypeTextAsync(It.IsAny<TextTarget>(), "a", It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Test]
    public async Task TypeText_OnlyClicks_WhenTheClickBroughtTheWindowToTheFront()
    {
        _desktop.ComesToFront = _ => true;

        var result = await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_desktop.Clicks, Has.Count.EqualTo(1));
        Assert.That(_keyboard.Invocations, Is.Empty);
    }

    [Test]
    public async Task TypeText_ClicksAgain_WhenAnotherFieldIsInTheSamePlace()
    {
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);
        var inputCount = _desktop.Get<InputGate>().Count(10);
        _desktop.Get<FrameStore>().Store(_desktop.Windows[0], [CreateField(3, 0)], null, inputCount);
        await TypeAsync("""{"element_index":3}""").ConfigureAwait(false);

        Assert.That(_desktop.Clicks, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task TypeText_RechecksTheTarget_WhenItsRoleChangesAtTheSameBounds()
    {
        var frames = _desktop.Get<FrameStore>();
        var window = _desktop.Windows[0];
        var field = CreateField(1, 0) with { Locator = null };
        frames.Store(window, [field], null, 0);
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);

        var button = field with { Role = "Button" };
        frames.Store(window, [button], null, _desktop.Get<InputGate>().Count(window.Handle));
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);

        Mock.Get(_desktop.Get<IPointerDispatcher>()).Verify(x => x.ClickAsync(
            It.Is<PointerTarget>(target => target.Role == "Button"),
            It.Is<PointerClick>(click => click.ForTyping),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task TypeText_ClicksAgain_WhenThePageMovedOnByItself()
    {
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);
        _keyboard
            .Setup(x => x.NeedsClickAsync(It.IsAny<TextTarget>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);

        Assert.That(_desktop.Clicks, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task TypeText_ClicksAgain_WhenAKeyMayHaveMovedOn()
    {
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);
        await _desktop.CallAsync("press_key", """{"window":10,"key":"Tab"}""").ConfigureAwait(false);
        var blind = await TypeAsync("{}").ConfigureAwait(false);
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(blind.Error, Is.Null);
        Assert.That(_desktop.Clicks, Has.Count.EqualTo(2));
    }

    [TestCase("a\\nb")]
    [TestCase("")]
    public async Task TypeText_DoesNotEvenClick_WhenTheTextCannotBeTyped(string text)
    {
        var result = await _desktop
            .CallAsync("type_text", $$"""{"window":10,"element_index":1,"text":"{{text}}"}""")
            .ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.InvalidText));
        Assert.That(_desktop.Clicks, Is.Empty);
    }

    [Test]
    public async Task TypeText_ReportsPartialInput_WhenCancelledAfterClickingTheField()
    {
        using var cancellation = new CancellationTokenSource();
        _desktop.OnClick = cancellation.Cancel;
        _keyboard
            .Setup(x => x.TypeTextAsync(It.IsAny<TextTarget>(), "a", cancellation.Token))
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));

        var arguments = JsonElement.Parse("""{"window":10,"element_index":1,"text":"a"}""");
        var result = await _desktop.Get<IComputerUseEngine>().ExecuteAsync("type_text", arguments, cancellation.Token)
            .ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_desktop.Clicks, Has.Count.EqualTo(1));
        Assert.That(_desktop.Get<InputGate>().Count(10), Is.EqualTo(1));
    }

    [Test]
    public async Task TypeText_MentionsItsClick_WhenTheFieldTakesNoText()
    {
        _keyboard
            .Setup(x => x.TypeTextAsync(It.IsAny<TextTarget>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ToolException(ToolErrors.UnsupportedInput, "The field is read-only."));

        var result = await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo(
            "partial_input: The control got a click, but no text. The field is read-only."));
    }

    [Test]
    public async Task TypeText_AsksToRepeatTheCall_WhenTheNamedFieldLostTheFocus()
    {
        await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);
        _keyboard
            .Setup(x => x.TypeTextAsync(It.IsAny<TextTarget>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ToolException(ToolErrors.ClickRequired, "Click the field."));

        var again = await TypeAsync("""{"element_index":1}""").ConfigureAwait(false);
        var other = await TypeAsync("""{"element_index":2}""").ConfigureAwait(false);
        var blind = await TypeAsync("{}").ConfigureAwait(false);

        const string Advice = "Something else took the focus from the field. Repeat the call.";
        using var scope = Assert.EnterMultipleScope();
        Assert.That(again.Text, Is.EqualTo($"click_required: {Advice}"));
        Assert.That(other.Text, Is.EqualTo($"partial_input: The control got a click, but no text. {Advice}"));
        Assert.That(blind.Text, Is.EqualTo("click_required: Click the field."));
    }

    private static ControlInfo CreateField(int index, int left)
    {
        var place = new PixelRect(left, 0, 10, 10);
        var locator = new Mock<IControlLocator>();
        locator.Setup(x => x.Locate(It.IsAny<WindowInfo>())).Returns(place);
        locator.Setup(x => x.FindsSameAs(locator.Object)).Returns(true);
        return new ControlInfo(
            index, 0, "Edit", $"Field {index}", string.Empty, true, false, place, null, null, locator.Object);
    }

    private ValueTask<ToolResult> TypeAsync(string place)
    {
        return _desktop.CallAsync("type_text", place.Replace("{", """{"window":10,"text":"a",""").Replace(",}", "}"));
    }
}
