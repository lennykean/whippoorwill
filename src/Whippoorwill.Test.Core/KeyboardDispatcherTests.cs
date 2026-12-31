using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class KeyboardDispatcherTests
{
    private static readonly KeyboardTarget Target = new(
        new PointerTarget(FakeWin32.Window, default(PixelPoint)), FakeWin32.Window.Handle);

    private FakeWin32 _win32 = null!;
    private IKeyboardDispatcher _subject = null!;

    [SetUp]
    public void SetUp()
    {
        _win32 = new FakeWin32();
        _subject = _win32.Get<IKeyboardDispatcher>();
    }

    [TearDown]
    public void TearDown()
    {
        _win32.Dispose();
    }

    [TestCase("aB3!", false, "Char:a,Char:B,Char:3,Char:!")]
    [TestCase("abc", true, "Char:a,Char:b,Char:c")]
    [TestCase("a\r\nb", true, "Char:a,Key:13,Char:b")]
    public async Task InsertText_SendsCharacters_ButKeysForLineBreaks(string text, bool paste, string expected)
    {
        await InsertAsync(text, paste).ConfigureAwait(false);

        Assert.That(_win32.Input, Is.EqualTo(expected.Split(',')));
    }

    [TestCase("ab", false, "Key:232,Char:a,Char:b")]
    [TestCase("a\r\nb", true, "Key:232,Char:a,Key:13,Key:232,Char:b")]
    public async Task InsertText_SendsAKeyWithoutAMeaningFirst_InABrowser(string text, bool paste, string expected)
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";

        await InsertAsync(text, paste).ConfigureAwait(false);

        Assert.That(_win32.Input, Is.EqualTo(expected.Split(',')));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void InsertText_ReturnsPartialInput_WhenTheTargetGainsFocus(bool paste)
    {
        _win32.OnDelay = () => _win32.Foreground = FakeWin32.Window.Handle;

        var error = Catch(() => InsertAsync("a!b", paste).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "Char:a" }));
    }

    [Test]
    public void InsertText_SendsNothing_WhenTheFieldIsDisabled()
    {
        _win32.Cursor.OnArrival = () => _win32.Enabled = false;

        var error = Catch(() => InsertAsync("a!b", paste: false).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.KeyboardTargetUnavailable));
        Assert.That(_win32.Input, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void InsertText_SendsNothing_WhenAnotherBrowserWindowIsInFrontDespiteOldFocus(bool paste)
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";
        _win32.Foreground = 300;

        var error = Catch(() => InsertAsync("a", paste).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.WindowUnavailable));
        Assert.That(_win32.Input, Is.Empty);
    }

    [TestCase("Chrome_RenderWidgetHostHWND", ToolErrors.ClickRequired)]
    [TestCase("DemoClass", null)]
    public async Task InsertText_SendsNothing_WhenItsBrowserIsElsewhere(string className, string? expected)
    {
        _win32.ClassName = className;
        _win32.Focus = 300;
        string? error = null;

        try
        {
            await InsertAsync("a", paste: false).ConfigureAwait(false);
        }
        catch (ToolException e)
        {
            error = e.Error;
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(expected));
        Assert.That(_win32.Input, Has.Count.EqualTo(expected is null ? 1 : 0));
    }

    [Test]
    public async Task InsertText_WaitsForTheFocus_RightAfterAClick()
    {
        (_win32.ClassName, _win32.Focus) = ("Chrome_RenderWidgetHostHWND", 300);
        var waits = 0;
        _win32.OnDelay = () => _win32.Focus = ++waits < 2 ? 300 : FakeWin32.Window.Handle;

        await InsertAsync("a", paste: false).ConfigureAwait(false);

        Assert.That(_win32.Input, Is.EqualTo(new[] { "Key:232", "Char:a" }));
    }

    [TestCase("abc", 2, false)]
    [TestCase("abc", 4, true)]
    [TestCase("a\nb", 2, true)]
    public void InsertText_Stops_WhenAnotherWindowOfTheBrowserGetsTheFocus(string text, int sent, bool paste)
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";
        _win32.OnDelay = () => _win32.Focus = _win32.Input.Count >= sent ? 300 : FakeWin32.Window.Handle;

        var error = Catch(() => InsertAsync(text, paste).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Has.Count.EqualTo(sent));
    }

    [TestCase("ab\nc", 1, "Char:a,Char:b", ToolErrors.PartialInput)]
    [TestCase("ab\nc\n", 2, "Char:a,Char:b,Key:13,Char:c,Key:13", null)]
    [TestCase("\na\n", 2, "Key:13,Char:a,Key:13", null)]
    [TestCase("ab", 1, "Char:a,Char:b", null)]
    public async Task PasteTextAsync_AsksForTheFocus_BeforeTheFirstEnter(
        string text,
        int movedAfter,
        string expected,
        string? error)
    {
        var checks = 0;
        var focus = new Mock<IKeyboardFocus>();
        focus.Setup(x => x.HasMovedAsync(false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++checks > movedAfter);
        string? actual = null;

        try
        {
            await _subject
                .PasteTextAsync(Target with { Focus = focus.Object }, text, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (ToolException e)
        {
            actual = e.Error;
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(actual, Is.EqualTo(error));
        Assert.That(_win32.Input, Is.EqualTo(expected.Split(',')));
    }

    [Test]
    public void BrowserResumeKey_ReportsPartialInput_WhenOnlyTheKeyDownArrives()
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";
        _win32.AcceptedMessages = 1;

        var error = Catch(() => InsertAsync("a", paste: false).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "Key:232" }));
    }

    [TestCase("Chrome_RenderWidgetHostHWND", true)]
    [TestCase("Chrome_RenderWidgetHostHWND", false)]
    [TestCase("Edit", false)]
    public void Input_StopsIfTargetComesToFrontDuringFocusCheck(string className, bool key)
    {
        _win32.ClassName = className;
        var focus = new Mock<IKeyboardFocus>();
        focus.Setup(x => x.HasMovedAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            _win32.Foreground = FakeWin32.Window.Handle;
            return false;
        });
        var target = Target with { Focus = focus.Object };

        var error = Catch(() => key
            ? _subject.PressKeyAsync(target, "Enter", CancellationToken.None).AsTask()
            : _subject.TypeTextAsync(target, "a", CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.KeyboardTargetUnavailable));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public async Task NeedsClickAsync_StopsAsking_WhenEveryAnswerTakesASecond()
    {
        var checks = 0;
        var focus = new Mock<IKeyboardFocus>();
        focus.Setup(x => x.HasMovedAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            checks++;
            _win32.Pass(TimeSpan.FromSeconds(1));
            return true;
        });
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";

        var isLost = await _subject
            .NeedsClickAsync(Target with { Focus = focus.Object }, CancellationToken.None)
            .ConfigureAwait(false);

        Assert.That((isLost, checks), Is.EqualTo((true, 2)));
    }

    [Test]
    public void Keys_DoNotAskForTheFocus_WhenTheBrowserHangs()
    {
        (_win32.ClassName, _win32.IsAnswering) = ("Chrome_RenderWidgetHostHWND", false);
        var focus = new Mock<IKeyboardFocus>(MockBehavior.Strict);
        var target = Target with { Focus = focus.Object };

        var typed = Catch(() => _subject.TypeTextAsync(target, "a", CancellationToken.None).AsTask());
        var pressed = Catch(() => _subject.PressKeyAsync(target, "Down", CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new[] { typed, pressed }, Is.All.EqualTo(ToolErrors.WindowUnresponsive));
        Assert.That(_win32.Input, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PasteTextAsync_ReportsWhetherTypingStartedWhenAFocusCheckIsCancelled(bool afterText)
    {
        var focus = new Mock<IKeyboardFocus>();
        var token = _win32.Cancellation.Token;
        focus.Setup(x => x.EnsureCanTypeAsync(afterText, true, token)).Returns(async () =>
        {
            await _win32.Cancellation.CancelAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return null;
        });

        using var scope = Assert.EnterMultipleScope();
        if (afterText)
        {
            Assert.That(Catch(PasteAsync), Is.EqualTo(ToolErrors.PartialInput));
            Assert.That(_win32.Input, Is.EqualTo(new[] { "Char:a" }));
        }
        else
        {
            Assert.CatchAsync<OperationCanceledException>(() => PasteAsync());
            Assert.That(_win32.Input, Is.Empty);
        }

        Task PasteAsync()
        {
            return _subject.PasteTextAsync(Target with { Focus = focus.Object }, "a\n", token).AsTask();
        }
    }

    [Test]
    public void BrowserFocus_RejectsEnterWhenFocusIsUnavailable()
    {
        var sample = new BrowserFocusReader.FocusSample(null);

        Assert.That(sample.CanType(lineBreak: true), Is.False);
    }

    [Test]
    public async Task BrowserFocus_CanCancelWhileTheProviderBlocksBeforeReturningATask()
    {
        using var cancellation = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = _win32.Get<BrowserFocusReader>();
        var query = reader.ObserveAsync(Read, cancellation.Token).AsTask();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            await cancellation.CancelAsync().ConfigureAwait(false);
            Assert.CatchAsync<OperationCanceledException>(() => query);
        }
        finally
        {
            release.Set();
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }

        Task<bool> Read()
        {
            started.SetResult();
            var released = release.Wait(TimeSpan.FromSeconds(5));
            finished.SetResult();
            return Task.FromResult(released);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BrowserFocus_GivesUp_WhenTheBrowserStopsAnsweringMeanwhile(bool typing)
    {
        var never = new TaskCompletionSource<List<FocusOwner>>().Task;
        var reader = _win32.Get<BrowserFocusReader>();
        var focus = new BrowserFocus(reader, FakeWin32.Window, 101, never);
        using var cancellation = new CancellationTokenSource(50);

        using var scope = Assert.EnterMultipleScope();
        Assert.CatchAsync<OperationCanceledException>(() => CheckAsync(cancellation.Token));
        Assert.That(Catch(() => CheckAsync(CancellationToken.None)), Is.EqualTo(ToolErrors.WindowUnresponsive));

        Task CheckAsync(CancellationToken token)
        {
            return typing
                ? focus.EnsureCanTypeAsync(false, true, token).AsTask()
                : focus.HasMovedAsync(true, token).AsTask();
        }
    }

    [TestCase(true, null)]
    [TestCase(false, ToolErrors.UnsupportedAction)]
    [TestCase(null, ToolErrors.WindowUnresponsive)]
    public async Task PressKeyAsync_TellsNothingToUndo_FromNoAnswer(bool? canUndo, string? expected)
    {
        (_win32.ClassName, _win32.CanUndo) = ("Edit", canUndo);
        string? error = null;

        try
        {
            await _subject.PressKeyAsync(Target, "Ctrl+Z", CancellationToken.None).ConfigureAwait(false);
        }
        catch (ToolException e)
        {
            error = e.Error;
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(expected));
        Assert.That(_win32.Input, Is.EqualTo(canUndo == true ? new[] { "Undo" } : []));
    }

    [TestCase(0, ToolErrors.InputRejected)]
    [TestCase(1, ToolErrors.PartialInput)]
    public void Keys_TellWhetherAnythingArrived_WhenTheApplicationRefusesAMessage(int accepted, string expected)
    {
        _win32.AcceptedMessages = accepted;

        var typed = Catch(() => InsertAsync("ab", paste: false).AsTask());
        _win32.Input.Clear();
        var pressed = Catch(() => _subject.PressKeyAsync(Target, "Down", CancellationToken.None).AsTask());

        Assert.That(new[] { typed, pressed }, Is.All.EqualTo(expected));
    }

    [TestCase("a!", 1)]
    [TestCase("\U0001F426!", 2)]
    public void InsertText_StopsAfterAWholeCharacter_WhenCancelled(string text, int sent)
    {
        _win32.OnDelay = _win32.Cancellation.Cancel;

        var error = Catch(() => InsertAsync(text, paste: false).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(text.Take(sent).Select(unit => $"Char:{unit}")));
    }

    [TestCase("long", true, "DemoClass")]
    [TestCase("a\tb", true, "DemoClass")]
    [TestCase("long", false, "Edit")]
    public void InsertText_SendsNothing_WhenTheTextDoesNotFit(string text, bool paste, string className)
    {
        _win32.ClassName = className;

        var error = Catch(() => InsertAsync(text == "long" ? new string('a', 2049) : text, paste).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.InvalidText));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public async Task PasteTextAsync_TakesLongTexts_InAnEditControl()
    {
        _win32.ClassName = "Edit";
        var text = new string('a', 2049);

        await InsertAsync(text, paste: true).ConfigureAwait(false);

        Assert.That(_win32.Input, Is.EqualTo(new[] { $"Replace:{text}" }));
    }

    [TestCase("Down", "Child", true)]
    [TestCase("Tab", "Child", false)]
    [TestCase("return", "Child", false)]
    [TestCase("Esc", "Child", false)]
    [TestCase("Tab", "Chrome_RenderWidgetHostHWND", true)]
    [TestCase("Enter", "SALSUBFRAME", true)]
    public async Task PressKeyAsync_ReturnsNoControlForTheNextKeys_WhenAnotherOneMayHaveTheFocus(
        string key,
        string className,
        bool expected)
    {
        _win32.ClassName = className;
        _win32.HasChild = true;
        var child = Target with { Receiver = 101 };

        var next = await _subject.PressKeyAsync(child, key, CancellationToken.None).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(((KeyboardTarget?)next)?.Receiver, Is.EqualTo(expected ? child.Receiver : null));
        Assert.That(next?.MayHaveMoved, Is.EqualTo(expected ? key != "Down" : null));
        Assert.That(_win32.Input, Has.Count.EqualTo(1));
    }

    [TestCase("Ctrl+S")]
    [TestCase("F13")]
    [TestCase("F0")]
    [TestCase("ä")]
    [TestCase("")]
    public void PressKeyAsync_SendsNothing_WhenTheKeyIsUnknown(string key)
    {
        var error = Catch(() => _subject.PressKeyAsync(Target, key, CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.UnsupportedKey));
        Assert.That(_win32.Input, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CutSelectionAsync_RemovesNothing_WhenTheSelectionChangesWhileItIsSaved(bool moved)
    {
        _win32.ClassName = "Edit";
        _win32.Selection = "original";
        string? saved = null;

        var error = Catch(() => _subject.CutSelectionAsync(Target, Save, CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.WindowChanged));
        Assert.That(saved, Is.EqualTo("original"));
        Assert.That(_win32.Input, Is.Empty);

        void Save(string text)
        {
            saved = text;
            if (moved)
            {
                _win32.SelectionStart = 50;
            }
            else
            {
                _win32.Selection = "changed";
            }
        }
    }

    [Test]
    public void CutSelectionAsync_RemovesNothing_WhenItCannotBeSaved()
    {
        _win32.ClassName = "Edit";
        _win32.Selection = "original";

        var error = Catch(() => _subject.CutSelectionAsync(Target, Save, CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.ClipboardUnavailable));
        Assert.That(_win32.Input, Is.Empty);

        static void Save(string text)
        {
            throw new ToolException(ToolErrors.ClipboardUnavailable);
        }
    }

    [TestCase("Button", false)]
    [TestCase("WindowsForms10.Button.app.0.1", true)]
    public void InsertText_RejectsAButtonLeftAsTheKeyboardReceiver(string className, bool paste)
    {
        _win32.ClassName = className;

        var error = Catch(() => InsertAsync(paste ? "\n" : "x", paste).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.UnsupportedInput));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void InsertText_Stops_WhenADialogDisablesTheWindowDuringTheLengthCheck()
    {
        _win32.ClassName = "Edit";
        Mock.Get(_win32.Get<IWin32Platform>())
            .Setup(x => x.HasEditRoomFor(Target.Receiver, 4, false))
            .Callback(() => _win32.Enabled = false)
            .Returns(true);

        var error = Catch(() => InsertAsync("Bern", paste: false).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.KeyboardTargetUnavailable));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void CutSelectionAsync_LeavesTheText_WhenTheWindowIsDisabledDuringTheFinalRead()
    {
        _win32.ClassName = "Edit";
        var copied = false;
        Mock.Get(_win32.Get<IWin32Platform>())
            .Setup(x => x.ReadEditSelection(Target.Receiver))
            .Callback(() => _win32.Enabled = !copied)
            .Returns(new EditSelection("keep", 0));

        var error = Catch(() => _subject
            .CutSelectionAsync(Target, _ => copied = true, CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(copied, Is.True);
        Assert.That(error, Is.EqualTo(ToolErrors.KeyboardTargetUnavailable));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void InsertText_Stops_WhenTheWindowComesForwardWhileCheckingTheLength()
    {
        _win32.ClassName = "Edit";
        Mock.Get(_win32.Get<IWin32Platform>())
            .Setup(x => x.HasEditRoomFor(Target.Receiver, 4, false))
            .Callback(() => _win32.Foreground = Target.Window.Handle)
            .Returns(true);

        var error = Catch(() => InsertAsync("Bern", paste: false).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.WindowChanged));
        Assert.That(_win32.Input, Is.Empty);
    }

    [TestCase(true, true, true)]
    [TestCase(false, false, true)]
    [TestCase(false, true, false)]
    public void SetValueAsync_StopsAfterSelectAll_WhenTheTargetChanges(bool comesForward, bool selected, bool enabled)
    {
        _win32.ClassName = "Edit";
        var city = new PointerTarget(FakeWin32.Window, new PixelRect(0, 0, 10, 4));
        var platform = Mock.Get(_win32.Get<IWin32Platform>());
        platform.Setup(x => x.GetWindowBounds(Target.Receiver)).Returns(city.Place);
        platform.Setup(x => x.IsAllSelectedInEdit(Target.Receiver)).Returns(() =>
        {
            if (comesForward)
            {
                _win32.Foreground = Target.Window.Handle;
            }

            _win32.Enabled = enabled;
            return selected;
        });

        var error = Catch(() => _subject.SetValueAsync(city, "Bern", CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "SelectAll" }));
    }

    [Test]
    public async Task SetValueAsync_UsesNativeMessages_ForAnEditInsideAChromiumHost()
    {
        _win32.Child = 12;
        _win32.HasChild = true;
        _win32.ClassName = "Edit";
        var host = FakeWin32.Window with { ClassName = "Chrome_WidgetWin_1" };
        var field = new PointerTarget(host, new PixelRect(0, 0, 10, 4));
        Mock.Get(_win32.Get<IWin32Platform>()).Setup(x => x.GetWindowBounds(_win32.Child)).Returns(field.Place);

        await _subject.SetValueAsync(field, "Bern", CancellationToken.None).ConfigureAwait(false);

        Assert.That(_win32.Input, Is.EqualTo(new[] { "SelectAll", "Replace:Bern" }));
    }

    [Test]
    public void SetValueAsync_SendsNothing_WhenTheElementMovesMeanwhile()
    {
        _win32.ClassName = "Edit";
        var city = new PointerTarget(FakeWin32.Window, new PixelRect(0, 0, 10, 4), Mock.Of<IControlLocator>());

        var error = Catch(() => _subject.SetValueAsync(city, "Bern", CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.WindowChanged));
        Assert.That(_win32.Input, Is.Empty);
    }

    private static string? Catch(Func<Task> act)
    {
        return Assert.CatchAsync<ToolException>(() => act())?.Error;
    }

    private ValueTask<TextTarget?> InsertAsync(string text, bool paste)
    {
        return paste
            ? _subject.PasteTextAsync(Target, text, _win32.Cancellation.Token)
            : _subject.TypeTextAsync(Target, text, _win32.Cancellation.Token);
    }
}
