using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Test.Core;

[TestFixture("chrome", Category = "chrome")]
[TestFixture("msedge", Category = "msedge")]
[TestFixture("brave", Category = "brave")]
[TestFixture("opera", Category = "opera")]
[TestFixture("vivaldi", Category = "vivaldi")]
[NonParallelizable]
public sealed class BrowserFocusTests(string browserName)
{
    private const string Desktop = "focus";

    [OneTimeSetUp]
    public void StartBrowser()
    {
        TestBrowser.WarmUp(browserName);
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void PageClicks_LeaveTheOtherWindowTyping()
    {
        WithWriter((page, bounds) =>
        {
            Assert.That(Click(1), Is.EqualTo("sent"));
            page.Expect("events[duone]");
            Assert.That(Click(2), Is.EqualTo("sent"));
            page.Expect("events[duonedutwo]");
            Assert.That(Click(0), Is.EqualTo("sent"));
            page.Expect("events[duonedutwoduplay]");
            Assert.That(Click(1, 15), Does.StartWith(ToolErrors.WindowUnavailable));
            var point = bounds.Center;
            var right = page.Call("click", $$"""{"x":{{point.X}},"y":{{point.Y}},"mouse_button":"right"}""");
            Assert.That(right.Error, Is.EqualTo(ToolErrors.WindowUnavailable));
            page.Expect("events[duonedutwoduplay]");

            string Click(int row, int offset = 0)
            {
                var x = bounds.Center.X + offset;
                var y = bounds.Center.Y + (row * bounds.Height);
                return page.Call("click", $$"""{"x":{{x}},"y":{{y}}}""").Text;
            }
        });
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void NamedClick_StillReachesACoveredPageAfterThePreviewEnds()
    {
        WithWriter((page, _) =>
        {
            var play = page.Find("Button \"Play\"");
            page.Expect("visibility[stopped]");
            Assert.That(page.Click(play), Is.EqualTo("sent"));
            page.Expect("events[duplay]");
        },
        coverTarget: true);
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void NamedClick_RejectsAnOverlappingButtonOnTheSamePage()
    {
        WithWriter((page, _) =>
        {
            var blocked = page.Click(page.Find("Button \"Save\""));
            var allowed = page.Click(page.Find("Button \"Play\""));

            using var scope = Assert.EnterMultipleScope();
            Assert.That(blocked, Does.StartWith(ToolErrors.Covered));
            Assert.That(allowed, Is.EqualTo("sent"));
            page.Expect("events[duplay]");
        });
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsAnUnnamedButtonUnderAnEmptyEditor()
    {
        WithWriter((page, _) =>
        {
            const string button = "Button #\"under\"";
            var typed = page.Type("hello", page.Find(button));
            var pasted = page.Paste("world", page.Find(button));

            using var scope = Assert.EnterMultipleScope();
            Assert.That(typed, Does.StartWith(ToolErrors.UnsupportedInput));
            Assert.That(pasted, Does.StartWith(ToolErrors.UnsupportedInput));
            page.Expect("over[]");
        });
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void SetValue_RejectsTheContainerOfAnEdit()
    {
        WithWriter((page, _) =>
        {
            var panel = page.Find("Group #\"panel\"");
            var result = page.Call("set_value", $$"""{"element_index":{{panel}},"value":"changed"}""");

            using var scope = Assert.EnterMultipleScope();
            Assert.That(result.Error, Is.EqualTo(ToolErrors.UnsupportedValue));
            page.Expect("inside[keep]");
        });
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void NamedText_UsesThePageWhenTheUserSwitchedWindowsAfterTheClick()
    {
        const string field = "Edit \"Message\"";
        WithWriter((page, _) =>
        {
            Assert.That(page.Type("hello", page.Find(field)), Is.EqualTo("sent"));
            page.Expect("field[hello]");
        },
        beforeSwitch: page =>
        {
            Assert.That(page.Click(page.Find(field)), Is.EqualTo("sent"));
            page.Expect("focus[field]");
        });
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void PageSelection_AcceptsLongSingleLineTextInOneOperation()
    {
        WithWriter((page, _) =>
        {
            const string field = "Edit \"Message\"";
            var value = new string('a', 2049);
            var sent = page.Type(value, page.Find(field));
            Assert.That(sent, Is.EqualTo("sent"));
            page.Expect("length[2049]");
            Assert.That(page.Press("Ctrl+A"), Is.EqualTo("sent"));
            var pasted = page.Paste("first\nsecond", page.Find(field));
            Assert.That(pasted, Does.StartWith(ToolErrors.InvalidText));
            page.Expect("length[2049]");
        });
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextCanFillAnEmptyField_AndReplaceOnlyAnExplicitSelection()
    {
        WithWriter((page, _) =>
        {
            const string field = "Edit \"Message\"";
            var index = page.Find(field);
            Assert.That(page.Type("hello", index), Is.EqualTo("sent"));
            page.Expect("field[hello]");
            Assert.That(page.Type("oops"), Does.StartWith(ToolErrors.UnsupportedInput));
            page.Expect("field[hello]");
            Assert.That(page.Press("Enter"), Does.StartWith(ToolErrors.WindowUnavailable));
            page.Expect("field[hello]");
            Assert.That(page.Press("Ctrl+A"), Is.EqualTo("sent"));
            page.Expect("selection[hello]");
            Assert.That(page.Paste("amélie", page.Find(field)), Is.EqualTo("sent"));
            page.Expect("field[amélie]");
            index = page.Find(field);
            var set = page.Call("set_value", $$"""{"element_index":{{index}},"value":"replacement"}""");
            Assert.That(set.Text, Is.EqualTo("sent"));
            page.Expect("field[replacement]");
        });
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextCannotReplaceAReadOnlyOrUnselectedField()
    {
        WithWriter((page, _) =>
        {
            var index = page.Find("Edit \"Fixed\"");
            var set = page.Call("set_value", $$"""{"element_index":{{index}},"value":"changed"}""");
            Assert.That(set.Error, Is.EqualTo(ToolErrors.UnsupportedValue));
            page.Expect("fixed[keep]");
            const string field = "Edit \"Alphabet\"";
            Assert.That(page.Type("changed", page.Find(field)), Does.StartWith(ToolErrors.UnsupportedInput));
            page.Expect("text[abcdefghijklmnopqrstuv]");
            Assert.That(page.Click(page.Find(field), 3), Is.EqualTo("sent"));
            page.Expect("selection[abcdefghijklmnopqrstuv]");
            Assert.That(page.Type("ok"), Is.EqualTo("sent"));
            page.Expect("text[ok]");
        });
    }

    [TestCase(7)]
    [TestCase(6)]
    [PrivateDesktop(Desktop)]
    public void Copy_RejectsASelectionRedirectedByThePage(int row)
    {
        WithWriter((page, bounds) =>
        {
            var x = bounds.X + (int)(bounds.Width * 0.1);
            var to = bounds.X + (int)(bounds.Width * 0.4);
            var y = bounds.Center.Y + (row * bounds.Height);
            var drag = page.Call("drag", $$"""{"x":{{x}},"y":{{y}},"to_x":{{to}},"to_y":{{y}}}""");
            Assert.That(drag.Text, Is.EqualTo("sent"));
            page.Expect("selection[abcdefghijklmnopqrstuv]");
            var copied = page.Call("copy", "{}");
            Assert.That(copied.Error, Is.EqualTo(ToolErrors.WindowChanged), copied.Text);
            if (row == 6)
            {
                var changed = page.Type("oops");
                Assert.That(changed, Does.StartWith(ToolErrors.WindowChanged));
                page.Expect("text[abcdefghijklmnopqrstuv]");
            }
        }, onSelection: "if (/^cdefgh/i.test(window.getSelection().toString())) text.select();");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Copy_ReadsTheTextOfAPageInsideOfThePage()
    {
        WithWriter((page, bounds) =>
        {
            page.Find("Text \"abcdefghijklmnopqrstuv\"");
            var (x, y) = (bounds.X + 450, bounds.Center.Y);
            var drag = page.Call("drag", $$"""{"x":{{x + 20}},"y":{{y}},"to_x":{{x + 80}},"to_y":{{y}}}""");
            Assert.That(drag.Text, Is.EqualTo("sent"));

            var copied = page.Call("copy", "{}");

            Assert.That(copied.Text, Does.Contain("cdefgh"));
        }, setup:
            """
            const frame = document.createElement('iframe');
            frame.srcdoc = '<body style="margin:0;font:16px/40px monospace">abcdefghijklmnopqrstuv';
            frame.style = 'position:absolute;top:0;left:450px;width:240px;height:40px;border:0';
            document.body.append(frame);
            """);
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void SelectAll_RejectsAReplacementValueEvenWhenThePageSelectsItAgain()
    {
        WithWriter((page, _) =>
        {
            Assert.That(page.Click(page.Find("Edit \"Alphabet\""), 3), Is.EqualTo("sent"));
            page.Expect("selection[replacement]");
            var copied = page.Call("copy", "{}");
            var changed = page.Type("oops");

            using var scope = Assert.EnterMultipleScope();
            Assert.That(copied.Error, Is.EqualTo(ToolErrors.WindowChanged), copied.Text);
            Assert.That(changed, Does.StartWith(ToolErrors.WindowChanged));
            page.Expect("text[replacement]");
        }, onSelection:
            """
            if (window.getSelection().toString() === "abcdefghijklmnopqrstuv") {
                text.value = "replacement";
                text.select();
            }
            """);
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void SelectAll_ReplacesAFieldAtTheSnapshotLimit()
    {
        WithWriter((page, _) =>
        {
            string[] answers = [page.Click(page.Find("Edit \"Alphabet\""), 3), page.Type("ok")];

            Assert.That(answers, Is.All.EqualTo("sent"));
            page.Expect("text[ok]");
        }, setup: $"text.value = 'x'.repeat({ClipboardText.MaxLength});");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void SelectAll_RejectsAFieldBeyondTheSnapshotLimit()
    {
        WithWriter((page, _) =>
        {
            var select = page.Click(page.Find("Edit \"Alphabet\""), 3);

            Assert.That(select, Does.StartWith(ToolErrors.UnsupportedInput));
        }, setup: $"text.value = 'x'.repeat({ClipboardText.MaxLength + 1});");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void DragMovesSlidersInEitherDirection_AndSelectsText()
    {
        WithWriter((page, bounds) =>
        {
            Assert.That(Drag(4, 0.5, 0.75), Is.EqualTo("sent"));
            page.Expect("slider[75]");
            Assert.That(Drag(5, 0.5, 0.75), Is.EqualTo("sent"));
            page.Expect("rtl[25]");
            Assert.That(Drag(6, 0.4, 0.1), Is.EqualTo("sent"));
            page.Expect("selection[cdefgh");
            var copied = page.Call("copy", "{}");
            Assert.That(copied.Text, Does.Contain("cdefgh"));
            page.Expect("selection[cdefgh");
            Assert.That(page.Type("oops"), Does.StartWith(ToolErrors.UnsupportedInput));
            page.Expect("text[abcdefghijklmnopqrstuv]");
            Assert.That(page.Press("Ctrl+A"), Is.EqualTo("sent"));
            page.Expect("selection[abcdefghijklmnopqrstuv]");
            var complete = page.Call("copy", "{}");
            var onPage = Drag(7, 0.1, 0.4);
            Assert.That(onPage, Is.EqualTo("sent"));
            page.Expect("selection[CDEFGH");
            var staticText = page.Call("copy", "{}");
            using var scope = Assert.EnterMultipleScope();
            Assert.That(complete.Text, Does.Contain("abcdefghijklmnopqrstuv"));
            Assert.That(staticText.Text, Does.Contain("CDEFGH"));
            Assert.That(Drag(1, 0.4, 0.6), Does.StartWith(ToolErrors.WindowUnavailable));

            string Drag(int row, double start, double end)
            {
                var x = bounds.X + (int)(bounds.Width * start);
                var to = bounds.X + (int)(bounds.Width * end);
                var y = bounds.Center.Y + (row * bounds.Height);
                return page.Call("drag", $$"""{"x":{{x}},"y":{{y}},"to_x":{{to}},"to_y":{{y}}}""").Text;
            }
        });
    }

    private void WithWriter(
        Action<BrowserPage, PixelRect> exercise,
        Action<BrowserPage>? beforeSwitch = null,
        bool coverTarget = false,
        string onSelection = "",
        string setup = "")
    {
        var win32 = new BrowserPlatform();
        using var desktop = new RealDesktop(platform: win32);
        using var browser = new TestBrowser(PrivateDesktopAttribute.GetName(Desktop), browserName)
        {
            UseDefaultRendering = true
        };

        // Visibility changes in the title would invalidate element indexes in unrelated tests.
        var visibility = coverTarget
            ? "if (hasStopped()) document.getElementById('visibility').textContent = 'stopped';"
            : "";
        var page = browser.Open(
            desktop,
            """
            <style>
            body{margin:0}
            button,div,input{margin:0;padding:0;border:0;display:block;width:200px;height:40px;font:16px/40px monospace}
            #save,#delete,#panel{position:absolute;top:0;left:230px}
            #panel{top:60px}
            #under,#over{position:absolute;top:120px;left:230px}
            </style>
            <button id=play>Play</button><div id=one></div><div id=two></div>
            <output id=length hidden></output><output id=visibility hidden></output>
            <input id=field aria-label=Message>
            <input type=range id=slider><input type=range id=rtl dir=rtl>
            <input id=text aria-label=Alphabet value=abcdefghijklmnopqrstuv><div>ABCDEFGHIJKLMNOPQRSTUV</div>
            <input id=fixed aria-label=Fixed readonly value=keep>
            <p id=events></p><p id=selection></p>
            <button id=save>Save</button><button id=delete>Delete</button>
            <div id=panel role=group><input id=inside aria-label=Inside value=keep></div>
            <button id=under></button><input id=over aria-label=Over>
            <script>
            STOPWATCH
            SETUP
            setInterval(() => {
                document.getElementById('length').textContent = field.value.length;
                VISIBILITY
            }, 20);
            for (const type of ['mousedown', 'mouseup', 'click']) {
                document.addEventListener(type, e => {
                    document.querySelector('p').textContent += type[5] || e.target.id;
                });
            }
            document.addEventListener('selectionchange', () => {
                ON_SELECTION
                document.getElementById('selection').textContent = window.getSelection().toString();
            });
            </script>
            """.Replace("STOPWATCH", TestBrowser.StopWatch)
                .Replace("VISIBILITY", visibility).Replace("SETUP", setup).Replace("ON_SELECTION", onSelection),
            hasAddressBar: true);
        var catalog = desktop.Get<IWindowCatalog>();
        var target = catalog.Enumerate().Single(w => w.Title.StartsWith("Page play[", StringComparison.Ordinal));
        page.Find("Button \"Play\"");
        var button = desktop.Get<UiaTree>().ReadVisible(target.Handle, maxDepth: 64).Select(t => t.Element)
            .First(x => x.AutomationId == "play");
        var bounds = button.GetBounds(target)!.Value;
        beforeSwitch?.Invoke(page);
        var user = browser.Open(
            desktop,
            """
            <input id=writer autofocus value=writing><p id=lost>0</p><p id=caret></p>
            <script>
            writer.setSelectionRange(2,5);
            window.addEventListener('blur', () => lost.textContent++, true);
            setInterval(() => caret.textContent = writer.selectionStart + '-' + writer.selectionEnd, 20);
            </script>
            """,
            hasAddressBar: false);
        user.Expect("caret[2-5] focus[writer]");
        var front = catalog.Enumerate().Single(w => w.Title.StartsWith("Page writer[", StringComparison.Ordinal));
        var receiver = win32.GetFocusedWindow(target.Handle);
        Assert.That((front.ProcessId, win32.GetRootAncestor(receiver)), Is.EqualTo((target.ProcessId, front.Handle)));

        if (coverTarget)
        {
            var area = win32.GetWindowBounds(target.Handle)!.Value;
            var cover = desktop.Show();
            cover.Bounds = new Rectangle(area.X - 50, area.Y - 50, area.Width + 100, area.Height + 100);
            cover.TopMost = true;
            Application.DoEvents();
            page.Expect("visibility[stopped]");
        }

        win32.Browser = target.Handle;
        exercise(page, bounds);

        // A menu can consume the next key without changing reported focus.
        user.Expect("writer[writing] lost[0] caret[2-5] focus[writer]");
        Assert.That(win32.GetFocusedWindow(target.Handle), Is.EqualTo(receiver));
        win32.PostKey(front.Handle, 0x20, down: true);
        win32.PostKey(front.Handle, 0x20, down: false);
        user.Expect("writer[wr ng] lost[0] caret[3-3] focus[writer]");
    }

    /// <summary>Uses the browser thread's focused window as the foreground on a private desktop.</summary>
    private sealed class BrowserPlatform : Win32Platform
    {
        internal nint Browser { get; set; }

        public override nint GetForegroundWindow()
        {
            return Browser == 0 ? 0 : GetRootAncestor(GetFocusedWindow(Browser));
        }
    }
}
