using NUnit.Framework;

using Whippoorwill.Windows.Input;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class TargetClassifierTests
{
    [TestCase("Chrome_WidgetWin_1", "Chrome_RenderWidgetHostHWND", true, true)]
    [TestCase("Chrome_WidgetWin_0", "Edit", true, true)]
    [TestCase("NativeHost", "Chrome_RenderWidgetHostHWND", true, false)]
    [TestCase("NativeHost", "Edit", false, false)]
    public void AnEmbeddedViewNeedsTheFocusGuardButDoesNotQualifyItsHostForPageActions(
        string window,
        string receiver,
        bool guard,
        bool page)
    {
        using var scope = Assert.EnterMultipleScope();
        Assert.That(TargetClassifier.IsChromium(window, receiver), Is.EqualTo(guard));
        Assert.That(TargetClassifier.IsChromiumWindow(window), Is.EqualTo(page));
    }
}
