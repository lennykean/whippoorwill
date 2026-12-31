using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

/// <summary>Verifies which page control actually receives input when several share a window handle.</summary>
[TestFixture("chrome", Category = "chrome")]
[TestFixture("msedge", Category = "msedge")]
[TestFixture("brave", Category = "brave")]
[TestFixture("opera", Category = "opera")]
[TestFixture("vivaldi", Category = "vivaldi")]
[NonParallelizable]
public sealed class BrowserTests(string browserName)
{
    private const string Desktop = "browser";
    private const string Sent = "sent";

    private const string MovingPage =
        """
        <label for=a>Code</label>
        <input id=a oninput="if (value.length == 4) document.getElementById('b').focus()">
        <input id=b aria-label=Account>
        """;

    private const string RedirectedPage =
        """
        <input id=a aria-label=First oninput="b.focus(); b.select(); b.setAttribute('aria-activedescendant','choice')">
        <input id=b aria-label=Second value=keep aria-controls=list aria-autocomplete=list>
        <ul id=list role=listbox><li id=choice role=option>Other</li></ul>
        """;

    /// <summary>Rebuilds commands on open and on text changes, highlighting the first match.</summary>
    private const string PalettePage =
        """
        <input id=a aria-label=Name onkeydown="if (event.key == 'F2') { palette.hidden = false; q.focus(); show(); }">
        <div id=palette hidden><input id=q RELATION aria-label=Command><div id=list role=LIST></div></div>
        <button id=b onclick="this.id = 'pressed'">Delete</button><p id=chosen></p>
        <script>
        const [a, palette, q, list, chosen] = ['a', 'palette', 'q', 'list', 'chosen']
            .map(id => document.getElementById(id));
        function show() {
            const found = ['copy', 'cut', 'paste'].filter(name => name.startsWith(q.value));
            const entries = found.map(name => `<div role=ENTRY tabindex=-1 id=${name}>${name}</div>`);
            list.innerHTML = entries.join('');
            q.setAttribute('aria-activedescendant', found[0]);
        }
        q.oninput = show;
        q.onkeydown = e => {
            if (e.key != 'Enter') return;
            chosen.textContent = list.children[0].textContent;
            palette.hidden = true;
            a.focus();
        };
        </script>
        """;

    private TestBrowser _browser = null!;
    private RealDesktop _desktop = null!;

    [OneTimeSetUp]
    public void StartBrowser()
    {
        _browser = new TestBrowser(PrivateDesktopAttribute.GetName(Desktop), browserName);
    }

    [OneTimeTearDown]
    public void StopBrowser()
    {
        _browser?.Dispose();
    }

    [SetUp]
    public void SetUp()
    {
        _desktop = new RealDesktop();
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            _browser.CloseOldPages(_desktop);
        }
        finally
        {
            _desktop.Dispose();
        }
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Dispose_LeavesOtherProfilesAlone_EvenIfTheyHaveNoRunningProcess()
    {
        using var neighbor = new TestBrowser(PrivateDesktopAttribute.GetName(Desktop), browserName);
        var marker = Path.Combine(neighbor.Folder, "notes.txt");
        File.WriteAllText(marker, "keep");
        string folder;
        using (var browser = new TestBrowser(PrivateDesktopAttribute.GetName(Desktop), browserName))
        {
            folder = browser.Folder;
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(Directory.Exists(folder), Is.False);
        Assert.That(File.ReadAllText(marker), Is.EqualTo("keep"));
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsAButtonByPointOnAFreshPage()
    {
        using var browser = new TestBrowser(PrivateDesktopAttribute.GetName(Desktop), browserName);
        var page = browser.Open(
            _desktop,
            """
            <button style="position:fixed;inset:0;width:100%" onclick="count.textContent++">Delete</button>
            <p id=count>0</p>
            """,
            hasAddressBar: false);
        var typed = page.Call("type_text", """{"x":440,"y":340,"text":"hello"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed.Error, Is.EqualTo(ToolErrors.UnsupportedInput));
        page.Expect("count[0]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_FindsAnEditorByPointOnAFreshPage()
    {
        using var browser = new TestBrowser(PrivateDesktopAttribute.GetName(Desktop), browserName);
        var page = browser.Open(
            _desktop,
            """
            <input id=editor style="position:fixed;inset:0;width:100%">
            """,
            hasAddressBar: false);
        var typed = page.Call("type_text", """{"x":440,"y":340,"text":"hello"}""");

        Assert.That(typed.Text, Is.EqualTo(Sent));
        page.Expect("editor[hello]");
    }

    [TestCase("", "Edit", "", "Edit")]
    [TestCase("type=number", "Spinner", "", "Edit")]
    [TestCase("", "Edit", "type=number", "Spinner")]
    [TestCase("role=combobox", "ComboBox", "", "Edit")]
    [TestCase("", "Edit", "role=combobox", "ComboBox")]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsAnEditorCoveredByAnotherEditor(
        string lower, string lowerRole, string upper, string upperRole)
    {
        var page = Open(
            $$"""
            <style>input{position:absolute;left:20px;top:30px;width:240px}</style>
            <input id=lower aria-label=Lower {{lower}}><input id=upper aria-label=Upper {{upper}}>
            """);
        var typed = page.Type("12", page.Find($"{lowerRole} \"Lower\""));
        var pasted = page.Paste("34", page.Find($"{lowerRole} \"Lower\""));
        var allowed = page.Type("56", page.Find($"{upperRole} \"Upper\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.Covered));
        Assert.That(pasted, Does.StartWith(ToolErrors.Covered));
        Assert.That(allowed, Is.EqualTo(Sent));
        page.Expect("lower[] upper[56]");
    }

    [TestCase(true)]
    [TestCase(false)]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsTheEditorUnderneathWhenTheTopOneRefusesFocus(bool byPoint)
    {
        var page = Open(
            """
            <style>input{position:absolute;left:20px;top:30px;width:240px}</style>
            <input id=a aria-label=First value=keep autofocus onfocus="this.select()">
            <input id=b aria-label=Second onmousedown="event.preventDefault()">
            """);
        page.Expect("focus[a]");
        const string second = "Edit \"Second\"";
        var typed = byPoint ? page.TypeAt(second, "oops").Text : page.Type("oops", page.Find(second));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("a[keep] b[]");
    }

    [TestCase(true)]
    [TestCase(false)]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsAnOverlappingAnonymousFieldWithAHighlightedSuggestion(bool focused)
    {
        var page = Open(
            $$"""
            <style>input{position:absolute;left:20px;top:30px;width:240px}</style>
            <input aria-label=Name value=keep aria-controls=list {{(focused ? "autofocus" : "")}}
                onfocus="this.select(); this.setAttribute('aria-activedescendant','choice')"
                oninput="saved.value=value">
            <input aria-label=Name onmousedown="event.preventDefault(); this.previousElementSibling.focus()">
            <ul id=list role=listbox><li id=choice role=option>Ada</li></ul>
            <output id=saved>keep</output>
            """);
        if (focused)
        {
            page.Find("ListItem \"Ada\" selected");
        }

        var typed = page.TypeAt("Edit \"Name\"", "oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed.Text, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("saved[keep]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_CannotActivateAButtonThatKeptFocusAfterAClick()
    {
        var page = Open(
            """
            <button id=a onclick="count.textContent++">Dispatch</button><p id=count>0</p>
            """);
        page.Click(page.Find("Button \"Dispatch\""));
        page.Expect("count[1]");
        page.Expect("focus[a]");
        var typed = page.Type("abc");
        var pasted = page.Paste("\n");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.UnsupportedInput));
        Assert.That(pasted, Does.StartWith(ToolErrors.UnsupportedInput));
        page.Expect("count[1]");
    }

    [TestCase(true)]
    [TestCase(false)]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsNamingTheButtonAgainAfterItOpenedAnEditor(bool byPoint)
    {
        var page = Open(
            """
            <button onclick="editor.focus()">Reply</button><input id=editor>
            """);
        const string reply = "Button \"Reply\"";
        page.Click(page.Find(reply));
        page.Expect("focus[editor]");
        var typed = page.Type("oops", page.Find(reply));
        page.Click(page.Find(reply));
        var pasted = page.Paste("oops", page.Find(reply));
        var reopened = byPoint ? page.ClickPlace(reply) : page.Click(page.Find(reply));
        Assert.That(reopened, Is.EqualTo(Sent));
        var follow = page.Type("ok");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.UnsupportedInput));
        Assert.That(pasted, Does.StartWith(ToolErrors.UnsupportedInput));
        Assert.That(follow, Is.EqualTo(Sent));
        page.Expect("editor[ok]");
    }

    [TestCase("disabled")]
    [TestCase("onmousedown='event.preventDefault()'")]
    [PrivateDesktop(Desktop)]
    public void TextInput_PreservesThePreviousField_WhenTheClickCannotFocusItsTarget(string attribute)
    {
        var page = Open(
            $$"""
            <input id=a aria-label=First value=keep>
            <input id=b aria-label=Second {{attribute}}>
            """);
        page.Click(page.Find("Edit \"First\""), count: 3);
        page.Expect("focus[a]");
        var result = page.TypeAt("Edit \"Second\"", "oops");
        var follow = page.Type("again");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(
            attribute == "disabled" ? ToolErrors.UnsupportedInput : ToolErrors.PartialInput));
        Assert.That(follow, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("a[keep] b[]");
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsThePreviousSelectionAfterASeparateClick(bool byPoint, bool paste)
    {
        var page = Open(
            """
            <input id=a aria-label=First value=keep>
            <input id=b aria-label=Second onmousedown="event.preventDefault()">
            """);
        page.Click(page.Find("Edit \"First\""), count: 3);
        page.Expect("focus[a]");
        const string second = "Edit \"Second\"";
        var clicked = byPoint ? page.ClickPlace(second) : page.Click(page.Find(second));
        var result = paste ? page.Paste("oops", page.Find(second)) : page.Type("oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(clicked, Is.EqualTo(Sent));
        Assert.That(result, Does.StartWith(ToolErrors.KeyboardTargetUnavailable));
        Assert.That(page.Type("again"), Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("a[keep] b[]");
    }

    [TestCase("")]
    [TestCase("aria-controls=panel")]
    [PrivateDesktop(Desktop)]
    public void Copy_DoesNotFollowFocusIntoAnUnrelatedField(string relation)
    {
        var page = Open(
            $$"""
            <input id=a aria-label=Code value=first {{relation}} oninput="b.focus(); b.select()">
            <div id=panel><input id=b value=other></div>
            """);
        page.Click(page.Find("Edit \"Code\""), count: 3);
        var original = page.Call("copy", "{}");
        page.Type("x");
        page.Expect("focus[b]");
        var redirected = page.Call("copy", "{}");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(original.Text, Is.EqualTo("copied \"first\""));
        Assert.That(redirected.Error, Is.EqualTo(ToolErrors.ClickRequired), redirected.Text);
    }

    [TestCase("")]
    [TestCase("a.setAttribute('aria-activedescendant','choice')")]
    [PrivateDesktop(Desktop)]
    public void TextInput_RechecksTheEditorAtTheSamePointAfterAnOverlayAppears(string onOverlay)
    {
        var page = Open(
            $$"""
            <style>input{position:absolute;left:20px;top:30px;width:240px}</style>
            <input id=a aria-label=First value=keep aria-controls=list aria-autocomplete=list
                onmouseup="if(event.detail==3) {b.hidden=false; {{onOverlay}}}">
            <input id=b aria-label=Second hidden>
            <ul role=listbox id=list><li role=option id=choice>Ada</li></ul>
            """);
        Assert.That(page.ClickPlace("Edit \"First\"", count: 3), Is.EqualTo(Sent));
        page.Find("Edit \"Second\"");
        page.Expect("focus[a]");
        var typed = page.TypeAt("Edit \"Second\"", "right");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed.Text, Is.EqualTo(Sent));
        page.Expect("a[keep] b[right]");
    }

    [TestCase(true)]
    [TestCase(false)]
    [PrivateDesktop(Desktop)]
    public void TextInput_RetargetsTheRequestedEditor_WhenADifferentOneHighlightsAnOption(bool byPoint)
    {
        var page = Open(RedirectedPage);
        const string first = "Edit \"First\"";
        var start = byPoint ? page.TypeAt(first, "x").Text : page.Type("x", page.Find(first));
        Assert.That(start, Is.EqualTo(Sent));
        page.Expect("focus[b]");
        var typed = byPoint ? page.TypeAt(first, "y").Text : page.Type("y", page.Find(first));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[xy] b[keep]");
    }

    [TestCase(false, true)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(true, false)]
    [PrivateDesktop(Desktop)]
    public void TextInput_RequiresAClick_WhenAnotherFieldOwnsTheHighlightedOption(
        bool firstControlsList,
        bool secondControlsList)
    {
        var body = secondControlsList ? RedirectedPage : RedirectedPage.Replace("aria-controls=list", "");
        var page = Open(firstControlsList ? body.Replace("id=a ", "id=a aria-controls=list ") : body);
        Assert.That(page.Type("x", page.Find("Edit \"First\"")), Is.EqualTo(Sent));
        page.Expect("focus[b]");
        var typed = page.Type("oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("a[x] b[keep]");
    }

    [TestCase("text", "Edit")]
    [TestCase("number", "Spinner")]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsAnOverlayThatBlocksTheNamedEditor(string type, string role)
    {
        var page = Open(
            $$"""
            <style>#b,div{box-sizing:border-box;position:absolute;left:240px;top:8px;width:160px;height:28px}</style>
            <input id=a aria-label=First value=keep>
            <input id=b aria-label=Second type={{type}}><input id=c value=keep>
            <div role=group aria-label=Overlay onmousedown="event.preventDefault(); c.focus(); c.select()">Blocked</div>
            """);
        page.Click(page.Find("Edit \"First\""), count: 3);
        page.Expect("focus[a]");
        var typed = page.Type("oops", page.Find($"{role} \"Second\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.UnsupportedInput));
        page.Expect("a[keep] b[] c[keep]");
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    [PrivateDesktop(Desktop)]
    public void TextInput_StopsWhenARejectedClickTransfersFocusToAnotherEditor(bool previousFocus, bool inDialog)
    {
        const string third = "<input id=c aria-label=Third value=keep>";
        var page = Open(
            $$"""
            <input id=a aria-label=First>
            <input id=b aria-label=Second onmousedown="event.preventDefault(); c.focus(); c.select()">
            {{(inDialog ? $"<dialog open>{third}</dialog>" : third)}}
            """);
        if (previousFocus)
        {
            page.Click(page.Find("Edit \"First\""));
            page.Expect("focus[a]");
        }

        var result = page.Type("oops", page.Find("Edit \"Second\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("focus[c]");
        page.Expect("a[] b[] c[keep]");
    }

    [TestCase("tree", "<div id=choice role=treeitem tabindex=-1>Other</div>")]
    [TestCase("listbox", "<div id=choice role=option tabindex=-1>Other</div>")]
    [TestCase("listbox", "<button id=choice>Other</button>")]
    [TestCase("listbox", "<a href=# id=choice>Other</a>")]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsASelectionBehindAnotherEditorsHighlightedResult(string list, string entry)
    {
        var page = Open(
            $$"""
            <input id=a aria-label=First onmousedown="event.preventDefault(); b.focus(); b.select();
                b.setAttribute('aria-activedescendant','choice')">
            <input id=b aria-label=Second value=keep>
            <div role={{list}}>{{entry}}</div>
            """);
        var typed = page.Type("oops", page.Find("Edit \"First\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("a[] b[keep]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_CannotFollowAnExplicitClickIntoAPreexistingDialog()
    {
        var page = Open(
            """
            <input id=a aria-label=First onmousedown="event.preventDefault(); b.focus(); b.select()">
            <dialog open><input id=b aria-label=Second value=keep></dialog>
            """);
        page.Click(page.Find("Edit \"First\""));
        page.Expect("focus[b]");
        var typed = page.Type("oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.KeyboardTargetUnavailable));
        page.Expect("a[] b[keep]");
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, false)]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsACancelledLabelClick(bool explicitClick, bool byPoint)
    {
        var page = Open(
            """
            <input id=a aria-label=First value=keep>
            <label for=b onmousedown="event.preventDefault()" onclick="event.preventDefault()">Second</label>
            <input id=b>
            """);
        page.Click(page.Find("Edit \"First\""), count: 3);
        page.Expect("focus[a]");
        const string label = "Text \"Second\"";
        if (explicitClick)
        {
            var clicked = byPoint ? page.ClickPlace(label) : page.Click(page.Find(label));
            Assert.That(clicked, Is.EqualTo(Sent));
        }

        var result = explicitClick ? page.Type("oops") : page.Paste("oops", page.Find(label));

        using var scope = Assert.EnterMultipleScope();
        var error = explicitClick ? ToolErrors.KeyboardTargetUnavailable : ToolErrors.PartialInput;
        Assert.That(result, Does.StartWith(error));
        page.Expect("a[keep] b[]");
    }

    [TestCase("this.setAttribute('aria-activedescendant','choice')", "")]
    [TestCase("this.setAttribute('aria-activedescendant','choice')", "a.removeAttribute('aria-activedescendant')")]
    [TestCase("", "a.setAttribute('aria-activedescendant','choice')")]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsACancelledClickWhileSuggestionsChange(string onInput, string onCancel)
    {
        var page = Open(
            $$"""
            <input id=a aria-label=First aria-autocomplete=list aria-controls=list oninput="{{onInput}}">
            <ul role=listbox id=list><li role=option id=choice>Ada</li></ul>
            <input id=b aria-label=Second onmousedown="event.preventDefault(); {{onCancel}}">
            """);
        page.Type("A", page.Find("Edit \"First\""));
        page.Expect("a[A]");
        var result = page.Type("oops", page.Find("Edit \"Second\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("a[A]");
        page.Expect("b[]");
    }

    [TestCase("id=b")]
    [TestCase("")]
    [PrivateDesktop(Desktop)]
    public void TextInput_ReachesAnotherFieldThatHighlightsASuggestionOnFocus(string id)
    {
        var page = Open(
            $$"""
            <input id=a aria-label=First>
            <input {{id}} aria-label=Second aria-controls=list oninput="saved.value=value"
                onfocus="this.setAttribute('aria-activedescendant','choice')">
            <ul role=listbox id=list><li role=option id=choice>Ada</li></ul>
            <output id=saved></output>
            """);
        page.Type("A", page.Find("Edit \"First\""));
        page.Expect("a[A]");
        var typed = page.Type("B", page.Find("Edit \"Second\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[A]");
        page.Expect("saved[B]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsThePreviousSelectionAfterACancelledDrag()
    {
        var page = Open(
            """
            <input id=a aria-label=First value=keep>
            <input id=b aria-label=Second onmousedown="event.preventDefault()">
            <input id=c aria-label=Third>
            """);
        page.Click(page.Find("Edit \"First\""), count: 3);
        page.Expect("focus[a]");
        var from = page.Find("Edit \"Second\"");
        var to = page.Find("Edit \"Third\"");
        var drag = page.Call("drag", $$"""{"element_index":{{from}},"to_element_index":{{to}}}""");

        Assert.That(drag.Text, Is.EqualTo(Sent));
        var typed = page.Type("oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.KeyboardTargetUnavailable));
        page.Expect("a[keep] b[] c[]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void InspectControls_StopsAtTheRequestedDepthOnAVisiblePage()
    {
        var page = Open("<input id=shallow aria-label=Name>");
        page.Find("Edit \"Name\"");
        var window = _desktop.Get<IWindowCatalog>().Enumerate()
            .Single(w => w.Title.StartsWith("Page shallow[", StringComparison.Ordinal));
        var options = new InspectionOptions(100, 1, 100, IncludeHidden: false);
        var controls = _desktop.Get<IWindowInspector>().InspectControls(window, options, CancellationToken.None);

        Assert.That(controls, Is.Not.Null);
        Assert.That(controls.Controls.Select(c => c.Depth), Is.All.LessThanOrEqualTo(1));
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_SkipsTheHoverThatWouldRevealAButton()
    {
        var page = Open(
            """
            <style>input,button{position:absolute;left:10px;top:10px;width:260px;height:70px}</style>
            <input id=a aria-label=First onmousemove="document.querySelector('button').hidden=false">
            <button id=b hidden onclick="this.id='pressed'">Delete</button>
            """);
        var result = page.TypeAt("Edit \"First\"", "hello");

        Assert.That(result.Text, Is.EqualTo(Sent));
        page.Expect("a[hello] b[");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsAWebButtonBeforeClicking()
    {
        var page = Open(
            """
            <button onclick="count.textContent++">Delete</button><p id=count>0</p>
            """);
        var button = page.Find("Button \"Delete\"");
        var typed = page.Type("hello", button);
        var pasted = page.Paste("hello", page.Find("Button \"Delete\""));
        var aimed = page.TypeAt("Button \"Delete\"", "hello");
        var clicked = page.Click(page.Find("Button \"Delete\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.UnsupportedInput));
        Assert.That(pasted, Does.StartWith(ToolErrors.UnsupportedInput));
        Assert.That(aimed.Error, Is.EqualTo(ToolErrors.UnsupportedInput));
        Assert.That(clicked, Is.EqualTo(Sent));
        page.Expect("count[1]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReplacesTheSelection_WhenTheFieldIsNamedAgain()
    {
        var page = Open("<input id=a aria-label=Name>");
        var name = page.Find("Edit \"Name\"");

        page.Type("one", name);
        page.Type(" two", name);
        page.Expect("a[one two]");
        page.Click(name, count: 3);
        page.Type("three", name);

        page.Expect("a[three]");
    }

    /// <summary>Exercises a coordinate click before Chromium has built its accessibility tree.</summary>
    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReplacesTheSelection_OnALongPageThatNobodyLookedAt()
    {
        using var browser = new TestBrowser(PrivateDesktopAttribute.GetName(Desktop), browserName);
        var page = browser.Open(
            _desktop,
            """
            <input id=a aria-label=Name value="one two" style="width:100%;height:100vh"><div></div>
            <script>document.querySelector('div').innerHTML = 'text <a href=#>x</a> '.repeat(20000)</script>
            """,
            hasAddressBar: false);

        page.Call("click", """{"x":440,"y":340,"click_count":3}""");
        page.Find("Edit \"Name\"");
        var typed = page.Call("type_text", """{"x":440,"y":340,"text":"three"}""").Text;

        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[three]");
    }

    [TestCase("<input id=a aria-label=Person aria-autocomplete=list>")]
    [TestCase("<div id=a aria-label=Person aria-autocomplete=list contenteditable role=textbox>")]
    [PrivateDesktop(Desktop)]
    public void Keys_GoToTheField_WhileItsSuggestionsAreOpen(string field)
    {
        var page = Open(
            $$"""
            <p>Write to a person</p>{{field}}</div>
            <ul id=list role=listbox hidden><li role=option id=o0>Anna</li><li role=option id=o1>Annette</li></ul>
            <p id=chosen></p>
            <script>
            const [a, list, chosen] = ['a', 'list', 'chosen'].map(id => document.getElementById(id));
            let index = 0;
            const highlight = i => a.setAttribute('aria-activedescendant', 'o' + (index = i));
            a.setAttribute('aria-controls', 'list');
            a.oninput = () => { list.hidden = false; highlight(0); };
            a.onkeydown = e => {
                if (e.key == 'ArrowDown') highlight(1 - index);
                if (e.key == 'Enter') { chosen.textContent = list.children[index].textContent; e.preventDefault(); }
            };
            </script>
            """);
        var person = page.Find("Edit \"Person\"");

        page.Type("a", person);
        page.Find("ListItem \"Anna\" selected");
        var answers = new[] { page.Press("Down"), page.Type("n", person), page.Type("n"), page.Press("Down") };
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Find("ListItem \"Annette\" selected");
        page.Press("Enter");

        using var scope = Assert.EnterMultipleScope();
        page.Expect("a[ann]");
        page.Expect("chosen[Annette]");
    }

    [TestCase("listbox", "option", "aria-controls=list")]
    [TestCase("listbox", "option", "")]
    [TestCase("tree", "treeitem", "")]
    [TestCase("menu", "menuitem", "")]
    [PrivateDesktop(Desktop)]
    public void Keys_ReachAPalette_ThatAKeyOpened(string list, string entry, string relation)
    {
        var page = Open(PalettePage.Replace("LIST", list).Replace("ENTRY", entry).Replace("RELATION", relation));

        page.Type("x", page.Find("Edit \"Name\""));
        string[] first = [page.Press("F2"), page.Type("c"), page.Type("u"), page.Press("Down"), page.Press("Enter")];
        Assert.That(first, Is.All.EqualTo(Sent));
        page.Expect("chosen[cut]");

        string[] answers =
        [
            page.Type("y"), page.Press("F2"), page.Press("Backspace"), page.Press("Backspace"),
            page.Type("?"), page.Press("Down"), page.Press("Backspace"), page.Type("p"), page.Press("Enter")
        ];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("a[xy]");
        page.Expect("chosen[paste]");
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    [PrivateDesktop(Desktop)]
    public void TextInput_StopsWhenAPaletteTransfersFocusToAnotherEditor(bool highlight, bool returnToOpener)
    {
        var body = PalettePage.Replace("LIST", "listbox").Replace("ENTRY", "option").Replace("RELATION", "");
        var destination = returnToOpener ? "a" : "other";
        var page = Open(
            body +
            $$"""
            <input id=other value=keep>
            <ul role=listbox><li id=choice role=option>Other</li></ul>
            <script>
            q.addEventListener('input', () => {
                const target = {{destination}};
                target.focus();
                target.select();
                {{(highlight ? "target.setAttribute('aria-activedescendant', 'choice')" : "")}}
            });
            </script>
            """);
        page.Type("x", page.Find("Edit \"Name\""));
        string[] answers = [page.Press("F2"), page.Type("c")];
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect($"focus[{destination}]");
        var typed = page.Type("oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("a[x]");
        page.Expect("other[keep]");
        if (returnToOpener)
        {
            var named = page.Type("y", page.Find("Edit \"Name\""));
            Assert.That(named, Is.EqualTo(Sent));
            page.Expect("a[xy]");
        }
    }

    [TestCase(true, false, "")]
    [TestCase(false, false, "")]
    [TestCase(false, true, "")]
    [TestCase(false, true, "role=combobox aria-expanded=true")]
    [PrivateDesktop(Desktop)]
    public void TextInput_StopsWhenAPaletteDismissesItself(bool highlight, bool linked, string attributes)
    {
        var body = PalettePage.Replace("LIST", "listbox").Replace("ENTRY", "option").Replace("RELATION", attributes);
        body = linked
            ? body.Replace("id=a ", "id=a aria-controls=palette ")
            : body.Replace("aria-label=Command", "aria-label=Name");
        if (!highlight)
        {
            body = body.Replace("q.setAttribute('aria-activedescendant', found[0]);", "");
        }

        var page = Open(body +
            "<script>q.addEventListener('input', () => { palette.hidden = true; a.focus(); a.select() });</script>");
        page.Type("x", page.Find("Edit \"Name\""));
        string[] answers = [page.Press("F2"), page.Type("c")];
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("focus[a]");
        var typed = page.Type("oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("a[x]");
    }

    [TestCase("listbox", "option")]
    [TestCase("menu", "menuitem")]
    [PrivateDesktop(Desktop)]
    public void Copy_ReadsThePaletteEditorWithAHighlightedResult(string list, string entry)
    {
        var page = Open(
            PalettePage.Replace("LIST", list).Replace("ENTRY", entry).Replace("RELATION", "") +
            "<script>q.addEventListener('input', () => q.select());</script>");
        string[] answers = [page.Type("x", page.Find("Edit \"Name\"")), page.Press("F2"), page.Type("c")];
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("q[c]");
        var copied = page.Call("copy", "{}");

        Assert.That(copied.Text, Is.EqualTo("copied \"c\""));
    }

    [TestCase("listbox", "option")]
    [TestCase("menu", "menuitem")]
    [PrivateDesktop(Desktop)]
    public void TextInput_FollowsTheRecreatedEditorInAPalette(string list, string entry)
    {
        var page = Open(
            PalettePage.Replace("LIST", list).Replace("ENTRY", entry).Replace("RELATION", "") +
            """
            <script>
            q.addEventListener('input', () => {
                const copy = q.cloneNode();
                copy.value = q.value;
                q.replaceWith(copy);
                copy.focus();
                copy.setSelectionRange(1, 1);
            });
            </script>
            """);
        page.Type("x", page.Find("Edit \"Name\""));
        string[] answers = [page.Press("F2"), page.Type("c"), page.Type("u")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("q[cu]");
    }

    [TestCase("<button", "</button>")]
    [TestCase("<button", "</button>", "list.appendChild(b)")]
    [TestCase("<button role=menuitem", "</button>", "list.appendChild(b)", true)]
    [TestCase("<ul><li><button", "</button></li></ul>")]
    [TestCase("<div role=menu><button role=menuitem", "</button></div>")]
    [TestCase("<div role=menu><button role=menuitem", "</button></div>", "", true)]
    [TestCase("<div role=menu><button role=menuitem", "</button></div>", "list.appendChild(b.parentElement)", true)]
    [PrivateDesktop(Desktop)]
    public void Keys_NeedAClick_WhenAPaletteMovedTheFocusToAButton(
        string start,
        string end,
        string move = "",
        bool menu = false)
    {
        var body = PalettePage.Replace("LIST", menu ? "menu" : "listbox").Replace("ENTRY", menu ? "menuitem" : "option")
            .Replace("RELATION", "").Replace("<button", start).Replace("</button>", end);

        var page = Open(body +
            $$"""
            <script>
            q.addEventListener('input', () => {
                if (q.value === 'co') {
                    {{move}}
                    b.focus();
                }
            });
            </script>
            """);

        page.Type("x", page.Find("Edit \"Name\""));
        string[] typed = [page.Press("F2"), page.Type("c"), page.Type("o")];
        page.Expect("focus[b]");
        var pressed = page.Press("Enter");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.All.EqualTo(Sent));
        Assert.That(pressed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("b[");
    }

    [TestCase(false)]
    [TestCase(true)]
    [PrivateDesktop(Desktop)]
    public void Keys_RecheckThePaletteAfterBackspace(bool batch)
    {
        var body = PalettePage.Replace("LIST", "listbox").Replace("ENTRY", "option").Replace("RELATION", "");
        var page = Open(body +
            """
            <script>
            q.addEventListener('input', e => {
                if (e.inputType !== 'deleteContentBackward') return;
                const start = performance.now();
                while (performance.now() - start < 100) {}
                b.focus();
            });
            </script>
            """);
        page.Type("x", page.Find("Edit \"Name\""));
        Assert.That(new[] { page.Press("F2"), page.Type("co") }, Is.All.EqualTo(Sent));

        using var scope = Assert.EnterMultipleScope();
        if (batch)
        {
            var steps = page.CallBatch(
                ("press_key", """{"key":"Backspace"}"""),
                ("press_key", """{"key":"Enter"}"""));
            Assert.That(steps, Does.Contain(ToolErrors.ClickRequired));
        }
        else
        {
            Assert.That(page.Press("Backspace"), Is.EqualTo(Sent));
            Assert.That(page.Press("Enter"), Does.StartWith(ToolErrors.ClickRequired));
        }

        page.Expect("focus[b]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Keys_StayWithTheEditorAfterTypingDismissesABrowserSuggestion()
    {
        var page = Open(
            """
            <input id=a aria-label=Name list=names oninput="if (value.endsWith('x')) b.focus()">
            <datalist id=names><option>anna<option>annette</datalist>
            <button id=b onclick="this.id = 'pressed'">Delete</button>
            """);
        OpenSuggestions(page, page.Find("ComboBox \"Name\""));
        Assert.That(new[] { page.Press("Down"), page.Type("x") }, Is.All.EqualTo(Sent));
        page.Expect("focus[b]");
        var pressed = page.Press("Enter");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(pressed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("focus[b]");
    }

    [TestCase(false)]
    [TestCase(true)]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReusesTheNamedFieldAfterNavigatingBrowserSuggestions(bool typeFirst)
    {
        var page = Open(
            """
            <input id=a aria-label=Name list=names onmousedown="clicks.value++">
            <datalist id=names><option>anna<option>annette</datalist>
            <output id=clicks>0</output>
            """);
        var name = page.Find("ComboBox \"Name\"");
        OpenSuggestions(page, name);
        Assert.That(page.Press("Down"), Is.EqualTo(Sent));
        if (typeFirst)
        {
            Assert.That(page.Type("x"), Is.EqualTo(Sent));
        }

        Assert.That(page.Type("y", name), Is.EqualTo(Sent));
        page.Expect(typeFirst ? "a[annxy]" : "a[anny]");
        page.Expect("clicks[1]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_StaysInTheDialogAfterNavigatingBrowserSuggestions()
    {
        var page = Open(
            """
            <input aria-label=Search onclick="document.querySelector('dialog').show()">
            <dialog>
              <input id=a list=names>
              <datalist id=names><option>anna<option>annette</datalist>
            </dialog>
            """);
        page.Click(page.Find("Edit \"Search\""));
        OpenSuggestions(page);
        string[] answers = [page.Press("Down"), page.Type("x"), page.Type("y")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("a[annxy]");
    }

    [TestCase("annax", "Down", "Enter")]
    [TestCase("annx", "Escape")]
    [TestCase("annx", "Down")]
    [PrivateDesktop(Desktop)]
    public void TypeText_Arrives_AfterKeysForTheSuggestionsOfTheBrowser(string expected, params string[] keys)
    {
        var page = Open(
            """
            <input id=a aria-label=Name list=names><datalist id=names><option>anna<option>annette</datalist>
            <input id=b aria-label=City>
            """);
        var (name, city) = (page.Find("ComboBox \"Name\""), page.Find("Edit \"City\""));

        OpenSuggestions(page, name);

        // Chromium ignores Enter for the first half second after suggestions appear.
        Thread.Sleep(700);
        string[] answers = [.. keys.Select(page.Press), page.Type("x"), page.Type("Bern", city)];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect($"a[{expected}]");
        page.Expect("b[Bern]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_GoesOnToTheNextPart_WhenAPartOfADateIsNamed()
    {
        var page = Open("<input id=a aria-label=Day type=date>");

        string[] answers = [page.Type("03", page.Find("Spinner \"Month Day\"")), page.Type("03"), page.Type("2026")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("a[2026-03-03]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Click_FollowsTheNamedDateFieldAfterItMoves()
    {
        var page = Open(
            """
            <input id=a aria-label=Day type=date>
            <button id=b onclick="a.style.marginLeft='150px'; this.value='Moved'">Move</button>
            """);
        var move = page.Find("Button \"Move\"");
        var date = page.Find("Edit \"Day\"");
        Assert.That(page.Click(move), Is.EqualTo(Sent));
        page.Expect("b[Moved]");
        var clicked = page.Click(date);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(clicked, Is.EqualTo(Sent));
        page.Expect("focus[a]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_FillsADateField_WhosePartsHaveTheFocus()
    {
        var page = Open(
            """
            <input id=day aria-label=Day type=date style="width:400px">
            <p><input id=time aria-label=Time type=datetime-local style="width:400px">
            """);
        var (day, time) = (page.Find("Edit \"Day\""), page.Find("Edit \"Time\""));

        page.Click(day);
        string[] answers =
        [
            page.Type("0303"),
            page.Type("2026", day),
            page.Type("0404", time),
            page.Type("2026"),
            page.Press("Right"),
            page.Type("0505a", time)
        ];

        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("day[2026-03-03]");
        page.Expect("time[2026-04-04T05:05]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_NeedsAClick_WhenThePageMovedTheFocus()
    {
        var page = Open(MovingPage);

        page.Type("1234", page.Find("Edit \"Code\""));
        page.Expect("focus[b]");
        var typed = page.Type("x");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("a[1234] b[]");
    }

    [TestCase("Edit \"Code\"")]
    [TestCase("Text \"Code\"")]
    [PrivateDesktop(Desktop)]
    public void TypeText_ClicksTheFieldAgain_WhenThePageMovedTheFocus(string control)
    {
        var page = Open(MovingPage);
        var code = page.Find(control);

        page.Type("1234", code);
        page.Expect("focus[b]");
        var typed = page.Type("56", code);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[123456] b[]");
    }

    [TestCase("<input id=b>")]
    [TestCase("<input id=b type=password>")]
    [TestCase("<input id=b type=number>")]
    [TestCase("<input id=b role=combobox>")]
    [TestCase("<input id=b type=date>")]
    [TestCase("<input id=b type=time>")]
    [TestCase("<select id=b><option><option>5<option>x</select>")]
    [TestCase("<select id=b size=3><option>5<option>x</select>")]
    [TestCase("<button id=b>Delete</button>")]
    [TestCase("<button id=b>Delete</button>", "aria-controls=b")]
    [TestCase("<div role=group id=panel><button id=b>Delete</button></div>", "aria-controls=panel")]
    [TestCase("<div role=menu id=panel><div role=menu><button id=b>Delete</button></div></div>", "aria-controls=panel")]
    [TestCase("<div role=menu id=panel><button id=b>Delete</button></div>", "aria-controls=panel")]
    [TestCase("<a id=b href=#>Delete</a>")]
    [TestCase("<input id=b type=checkbox>")]
    [TestCase("<input id=b type=radio>")]
    [TestCase("<input id=b type=range>")]
    [TestCase("<div id=b role=tab tabindex=0>Details</div>")]
    [TestCase("<div id=b role=dialog tabindex=-1>Really?</div>")]
    [TestCase("<div id=b contenteditable>5</div>")]
    [TestCase("<details><summary id=b>More</summary></details>")]
    [PrivateDesktop(Desktop)]
    public void Keys_NeverReachAControl_ThatThePageMovedTheFocusTo(string control, string relation = "")
    {
        var page = Open(
            $$"""
            <input id=a aria-label=Code {{relation}}
                oninput="if (value.length == 4) document.getElementById('b').focus()">
            {{control}}<p id=keys></p>
            <script>
            document.getElementById('b').onkeydown = document.getElementById('b').onkeypress =
                e => document.getElementById('keys').textContent += e.key;
            </script>
            """);
        var code = page.Find("Edit \"Code\"");

        page.Type("1234", code);
        page.Expect("focus[b]");
        string[] blind = [page.Type("x"), page.Press("Enter")];
        var named = page.Type("56", code);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(blind, Is.All.StartWith(ToolErrors.ClickRequired));
        Assert.That(named, Is.EqualTo(Sent));
        page.Expect("a[123456]");
        page.Expect("keys[]");
    }

    [TestCase("<input id=a aria-label=Code", "Edit")]
    [TestCase("<input id=a aria-label=Code type=number", "Spinner")]
    [TestCase("<input id=a aria-label=Code role=combobox", "ComboBox")]
    [TestCase("<div id=a aria-label=Code contenteditable", "Group")]
    [PrivateDesktop(Desktop)]
    public void Keys_NeedAClick_WhenThePageMovedTheFocusFromAClickedPlace(string field, string role)
    {
        var page = Open(
            $$"""
            {{field}} oninput="if ((this.value ?? textContent).length == 4) document.getElementById('b').focus()"></div>
            <button id=b onclick="textContent = 'deleted'">Delete</button>
            """);

        page.ClickPlace($"{role} \"Code\"");
        page.Type("12");
        page.Type("34");
        page.Expect("focus[b]");
        string[] answers = [page.Type("x"), page.Press("Enter")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.StartWith(ToolErrors.ClickRequired));
        Assert.That(page.Find("Button \"Delete\""), Is.Positive);
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Paste_StopsBeforeEnter_WhenItsTextMovedTheFocus()
    {
        var page = Open(
            """
            <input id=a aria-label=Code oninput="if (value.length == 4) document.getElementById('b').focus()">
            <button id=b onclick="this.id = 'pressed'">Delete</button>
            """);

        var pasted = page.Paste("1234\n", page.Find("Edit \"Code\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(pasted, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("a[1234] b[");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Paste_AfterTab_StopsBeforeEnterWhenThePageFocusesAButton()
    {
        var page = Open(
            """
            <input aria-label=Start>
            <input id=a oninput="if (value.length == 4) document.getElementById('b').focus()">
            <button id=b onclick="this.id = 'pressed'">Delete</button>
            """);

        page.Click(page.Find("Edit \"Start\""));
        page.Press("Tab");
        page.Expect("focus[a]");
        var pasted = page.Paste("1234\n");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(pasted, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("a[1234] b[");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Paste_StopsAtALaterEnterWhenTheFirstOneFocusedAButton()
    {
        var page = Open(
            """
            <input id=a aria-label=Code onkeydown="if (event.key == 'Enter') {event.preventDefault(); b.focus()}">
            <button id=b onclick="this.id='pressed'">Dispatch</button>
            """);

        var pasted = page.Paste("one\n\n", page.Find("Edit \"Code\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(pasted, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("a[one] b[");
    }

    [TestCase("one\n\n")]
    [TestCase("one\ntwo\n")]
    [PrivateDesktop(Desktop)]
    public void Paste_StopsAtALaterEnter_WhenABusyPageReportsTheNewFocusLate(string text)
    {
        var page = Open(
            """
            <input id=a aria-label=Code onkeydown="
                if (event.key != 'Enter') return;
                event.preventDefault();
                b.focus();
                for (const start = performance.now(); performance.now() - start < 150;);">
            <button id=b onclick="this.id = 'pressed'">Dispatch</button>
            """);

        var pasted = page.Paste(text, page.Find("Edit \"Code\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(pasted, Does.StartWith(ToolErrors.PartialInput));
        page.Expect("a[one] b[");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Paste_FillsOneFieldAfterTheOther_WhenEnterMovesOn()
    {
        var page = Open(
            """
            <div onkeydown="if (event.key == 'Enter') event.target.nextElementSibling?.focus()">
            <input id=a aria-label=First><input id=b><input id=c></div>
            """);

        var pasted = page.Paste("one\ntwo\nthree", page.Find("Edit \"First\""));

        Assert.That(pasted, Is.EqualTo(Sent));
        page.Expect("a[one] b[two] c[three]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Keys_FollowTheFocus_WhenAnEarlierKeyMovedIt()
    {
        var page = Open(
            """
            <input id=a aria-label=Name onkeydown="if (event.key == 'ArrowDown') names.children[0].focus()">
            <div id=names onkeydown="if (event.key == 'ArrowDown') event.target.nextElementSibling.focus()">
            <button>Anna</button><button onclick="document.getElementById('b').textContent = 'Bert'">Bert</button></div>
            <p id=b></p>
            """);

        page.Type("a", page.Find("Edit \"Name\""));
        string[] answers = [page.Press("Down"), page.Press("Down"), page.Press("Enter")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("b[Bert]");
    }

    [TestCase(false)]
    [TestCase(true)]
    [PrivateDesktop(Desktop)]
    public void Keys_FollowTheAgent_ButNotThePageAfterThat(bool isBatch)
    {
        var page = Open(
            """
            <input id=a aria-label=Code onkeydown="if (event.key == 'ArrowDown') document.getElementById('b').focus()">
            <input id=b oninput="if (value.length == 4) document.getElementById('c').focus()">
            <button id=c onclick="this.id = 'pressed'">Delete</button>
            """);
        var code = page.Find("Edit \"Code\"");
        page.Type("one", code);

        if (isBatch)
        {
            var steps = page.CallBatch(("press_key", """{"key":"Down"}"""), ("type_text", """{"text":"12"}"""));
            Assert.That(steps, Does.StartWith("2 of 2 steps done"));
        }
        else
        {
            Assert.That(new[] { page.Press("Down"), page.Type("12") }, Is.All.EqualTo(Sent));
        }

        page.Type("34");
        page.Expect("focus[c]");
        string[] blind = [page.Type("x"), page.Press("Enter")];
        var named = page.Type(" two", code);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(blind, Is.All.StartWith(ToolErrors.ClickRequired));
        Assert.That(named, Is.EqualTo(Sent));
        page.Expect("a[one two] b[1234] c[");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_KeepsThePlaceOfTheCaret_AfterAKeyThatMovedIt()
    {
        var page = Open("<input id=a aria-label=Name>");
        var name = page.Find("Edit \"Name\"");

        page.Type("two", name);
        page.Press("Home");
        page.Type("one ", name);
        page.Press("End");
        page.Type(" three", name);

        page.Expect("a[one two three]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Keys_NeedAClick_WhenThePageMovedOnFromACompleteDate()
    {
        var page = Open(
            """
            <input id=a aria-label=Day type=date oninput="if (value > '2000') document.getElementById('b').focus()">
            <button id=b onclick="textContent = 'deleted'">Delete</button>
            """);

        Assert.That(page.Click(page.Find("Edit \"Day\"")), Is.EqualTo(Sent));
        var first = page.Find("Spinner \"Month Day\"");
        string[] typed = [page.Type("03", first), page.Type("03"), page.Type("2026")];
        Assert.That(typed, Is.All.EqualTo(Sent));
        page.Expect("focus[b]");
        var pressed = page.Press("Enter");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(pressed, Does.StartWith(ToolErrors.ClickRequired));
        Assert.That(page.Find("Button \"Delete\""), Is.Positive);
    }

    /// <summary>Models a code editor that routes clicks to a small text field in one corner.</summary>
    [TestCase(true)]
    [TestCase(false)]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReplacesALine_InAnEditorThatHidesItsField(bool isNamed)
    {
        var page = Open(
            """
            <div id=editor style="position:relative;height:200px">
            <textarea id=t aria-label=Editor style="position:absolute;left:0;top:0;width:1px;height:1em;opacity:0">
            </textarea><pre id=a style="font-size:20px;margin:30px">let x</pre></div>
            <script>
            const [editor, t, a] = ['editor', 't', 'a'].map(id => document.getElementById(id));
            let isSelected = false;
            editor.onmousedown = e => { e.preventDefault(); t.value = ''; t.focus(); isSelected = e.detail == 3; };
            t.oninput = () => {
                a.textContent = isSelected ? t.value : a.textContent + t.value;
                isSelected = false;
                t.value = '';
            };
            </script>
            """);
        var line = page.Find("Text \"let x\"");

        page.Click(line);
        page.Expect("focus[t]");
        Assert.That(page.Click(line, count: 3), Is.EqualTo(Sent));
        string[] answers = [page.Type("Z", isNamed ? line : null), page.Type("!")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("a[Z!]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TextInput_KeepsTheCaret_WhenManyControlsPrecedeTheEditor()
    {
        var page = Open(
            """
            <div style="font-size:1px"></div>
            <input id=a aria-label=Person aria-controls=list
                oninput="this.setAttribute('aria-activedescendant', 'option')">
            <ul id=list role=listbox><li id=option role=option>Anna</ul>
            <script>document.querySelector('div').innerHTML = '<a href=#>x</a>'.repeat(80)</script>
            """);
        Assert.That(page.Type("a", page.Find("Edit \"Person\"")), Is.EqualTo(Sent));
        page.Expect("focus[a]");
        var typed = page.Type("n");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[an]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_IsQuick_WithSuggestionsOnALongPage()
    {
        var page = Open(
            """
            <input id=a aria-label=Person role=combobox aria-controls=list
                oninput="this.setAttribute('aria-activedescendant', 'option')">
            <ul id=list role=listbox><li id=option role=option>Anna</ul><div></div>
            <script>document.querySelector('div').innerHTML = '<p>text <a href=#>link</a>'.repeat(20000)</script>
            """);
        var person = page.Find("ComboBox \"Person\"");
        page.Type("a", person);
        page.Find("ListItem \"Anna\" selected");

        var started = Stopwatch.GetTimestamp();
        string[] answers = [page.Type("n", person), page.Type("n")];
        var time = Stopwatch.GetElapsedTime(started);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        Assert.That(time, Is.LessThan(TimeSpan.FromSeconds(1.5)));
        page.Expect("a[ann]");
    }

    [TestCase("srcdoc")]
    [TestCase("sandbox=allow-scripts srcdoc")]
    [PrivateDesktop(Desktop)]
    public void Keys_StayInAFrame_UntilItMovesTheFocus(string kind)
    {
        var page = Open(
            $$"""
            <iframe {{kind}}="<input id=a aria-label=Code oninput='if (value.length == 4) b.focus()'>
            <button id=b onclick='textContent = `Deleted`'>Delete</button>"></iframe>
            """);
        var code = page.Find("Edit \"Code\"");

        string[] typed = [page.Type("1", code), page.Type("2", code), page.Type("34")];
        page.Find("Edit \"Code\" =\"1234\"");
        var pressed = page.Press("Enter");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.All.EqualTo(Sent));
        Assert.That(pressed, Does.StartWith(ToolErrors.ClickRequired));
        Assert.That(page.Find("Button \"Delete\""), Is.Positive);
    }

    [TestCase("<input id=a aria-label=Code", "Edit")]
    [TestCase("<input id=a aria-label=Code role=combobox", "ComboBox")]
    [TestCase("<input id=a aria-label=Code type=number", "Spinner")]
    [PrivateDesktop(Desktop)]
    public void TypeText_ClicksTheFieldAgain_WhenThePageDropsTheFocus(string field, string role)
    {
        var page = Open($"{field} oninput=\"if (value.length == 2) blur()\">");
        var code = page.Find($"{role} \"Code\"");

        page.Type("12", code);
        page.Expect("focus[]");
        var blind = page.Type("9");
        var named = page.Type("34", code);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(blind, Does.StartWith(ToolErrors.ClickRequired));
        Assert.That(named, Is.EqualTo(Sent));
        page.Expect("a[1234]");
    }

    [TestCase("City", "")]
    [TestCase("Name", "other.setAttribute('aria-activedescendant', 'choice')")]
    [PrivateDesktop(Desktop)]
    public void TextInput_StopsWhenAnUnidentifiedFieldReplacesAnotherAtTheSamePoint(string name, string highlight)
    {
        var page = Open(
            $$"""
            <input aria-label=Name oninput="
                const other = this.nextElementSibling; this.remove(); other.hidden = false;
                other.focus(); other.select(); {{highlight}}">
            <input aria-label={{name}} hidden value=keep oninput="saved.value=value" onfocus="saved.value=value">
            <output id=saved></output>
            <div role=listbox><div id=choice role=option>Other</div></div>
            """);
        Assert.That(page.Type("x", page.Find("Edit \"Name\"")), Is.EqualTo(Sent));
        page.Expect("saved[keep]");
        var typed = page.Type("oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("saved[keep]");
    }

    [TestCase("")]
    [TestCase("aria-activedescendant=choice")]
    [PrivateDesktop(Desktop)]
    public void TextInput_RejectsTheSameSuggestionInADifferentEditor(string highlight)
    {
        var page = Open(
            $$"""
            <style>input{position:absolute;left:20px;top:30px;width:240px}</style>
            <input aria-label=Name aria-controls=list {{highlight}}
                oninput="const other = this.nextElementSibling; other.hidden = false; other.focus(); other.select()">
            <input aria-label=Name hidden value=keep aria-controls=list aria-activedescendant=choice
                onfocus="saved.value=value" oninput="saved.value=value">
            <div id=list role=listbox><div id=choice role=option>Other</div></div>
            <output id=saved></output>
            """);
        Assert.That(page.Type("x", page.Find("Edit \"Name\"")), Is.EqualTo(Sent));
        page.Expect("saved[keep]");
        var typed = page.Type("oops");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("saved[keep]");
    }

    [TestCase("onfocus")]
    [TestCase("oninput")]
    [PrivateDesktop(Desktop)]
    public void TypeText_RecognizesANamedEditorThatWidensOnFocus(string highlight)
    {
        var page = Open(
            $$"""
            <style>input:focus{width:360px}</style>
            <input aria-label=Name aria-controls=list onmousedown="clicks.value++"
                {{highlight}}="this.setAttribute('aria-activedescendant','choice')">
            <script>
            const input = document.querySelector('input');
            input.addEventListener('input', () => saved.value = input.value);
            input.onkeydown = e => {
                if (e.key == 'ArrowDown') {
                    e.preventDefault();
                    input.setSelectionRange(1, 2);
                }
            };
            </script>
            <div id=list role=listbox><div id=choice role=option>Other</div></div>
            <output id=saved></output><output id=clicks>0</output>
            """);
        var name = page.Find("Edit \"Name\"");
        Assert.That(page.Type("x", name), Is.EqualTo(Sent));
        page.Expect("saved[x]");
        string[] answers = [page.Type("y"), page.Press("Down"), page.Type("z", name)];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("saved[xz]");
        page.Expect("clicks[1]");
    }

    [TestCase("copy.ariaLabel = 'Copy';", "Edit \"Copy\"")]
    [TestCase("copy.setAttribute('aria-activedescendant', 'option');", "ListItem \"Anna\" selected")]
    [TestCase("this.before(document.getElementById('b').cloneNode(true).content);", "Text \"Checking\"")]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReachesTheCopy_WhenThePageReplacesTheField(string change, string sign)
    {
        var page = Open(
            $$"""
            <template id=b><p style="height:100px">Checking</p></template>
            <input id=a aria-label=Name oninput="
                const copy = cloneNode(); copy.value = value; copy.oninput = null; {{change}}
                this.replaceWith(copy); copy.focus(); copy.setSelectionRange(9, 9)">
            <ul role=listbox><li role=option id=option>Anna</li></ul>
            """);

        page.Type("a", page.Find("Edit \"Name\""));
        page.Find(sign);
        var typed = page.Type("b");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[ab]");
    }

    [TestCase("<a id=o href=#>Anna</a>")]
    [TestCase("<button id=o>Anna</button>")]
    [TestCase("<div role=option id=o tabindex=-1>Anna</div>")]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReachesTheField_WhoseSuggestionCouldTakeKeysItself(string suggestion)
    {
        var page = Open(
            $$"""
            <input id=a aria-label=Person aria-autocomplete=list aria-controls=list
                oninput="this.setAttribute('aria-activedescendant', 'o')">
            <div id=list><div role=listbox>{{suggestion}}</div></div>
            """);
        var person = page.Find("Edit \"Person\"");

        page.Type("a", person);
        page.Expect("a[a]");
        string[] answers = [page.Type("n", person), page.Type("n")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("a[ann]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Keys_ReachTheField_WhoseHighlightedOptionBelongsToNoKnownList()
    {
        var page = Open(
            """
            <input id=a aria-label=Person oninput="this.setAttribute('aria-activedescendant', 'o')"
                onkeydown="if (event.key == 'Enter') document.getElementById('chosen').textContent = 'Anna'">
            <div role=listbox><div role=option id=o tabindex=-1>Anna</div></div><p id=chosen></p>
            """);

        page.Type("a", page.Find("Edit \"Person\""));
        page.Find("ListItem \"Anna\" selected");
        string[] answers = [page.Type("n"), page.Press("Enter")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("a[an]");
        page.Expect("chosen[Anna]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReachesTheSearchField_ThatAComboBoxOpened()
    {
        var page = Open(
            """
            <div role=combobox aria-label=Fruit tabindex=0
                onclick="document.getElementById('a').hidden = false; document.getElementById('a').focus()">
            Choose</div><p><input id=a hidden>
            """);

        page.Click(page.Find("ComboBox \"Fruit\""));
        var typed = page.Type("one");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[one]");
    }

    [TestCase(true)]
    [TestCase(false)]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReachesTheFieldInADialog_ThatAnotherFieldOpened(bool isNamed)
    {
        var page = Open(
            """
            <input aria-label=Search onclick="document.querySelector('dialog').show()">
            <dialog><input id=a></dialog>
            """);
        var search = page.Find("Edit \"Search\"");

        page.Click(search);
        string[] answers = [page.Type("one", isNamed ? search : null), page.Type(" two")];

        using var scope = Assert.EnterMultipleScope();
        Assert.That(answers, Is.All.EqualTo(Sent));
        page.Expect("a[one two]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_ClicksTheFieldAgain_WhenAnotherWindowOfTheBrowserHasTheFocus()
    {
        var page = Open("<input id=a aria-label=Name>");
        var name = page.Find("Edit \"Name\"");
        page.Type("one", name);
        page.Expect("a[one]");

        var other = Open("<input id=b autofocus>");
        other.Expect("focus[b]");
        var blind = page.Type("x");
        var named = page.Type(" two", name);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(blind, Does.StartWith(ToolErrors.ClickRequired));
        Assert.That(named, Is.EqualTo(Sent));
        page.Expect("a[one two]");
        other.Expect("b[]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Click_StaysASingleClick_AtTheSamePlaceInAnotherWindowOfTheBrowser()
    {
        const string Field = "<input id=a aria-label=Name size=60 value='two words'>";
        var (one, other) = (Open(Field), Open(Field));
        var (name, otherName) = (one.Find("Edit \"Name\""), other.Find("Edit \"Name\""));

        one.Click(name);
        other.Click(otherName);
        other.Type(" more");

        other.Expect("a[two words more]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_FollowsTheFocus_AfterTab()
    {
        var page = Open("<input id=a aria-label=Name><input id=b aria-label=City>");

        page.Type("one", page.Find("Edit \"Name\""));
        page.Press("Tab");
        var typed = page.Type("two");

        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[one] b[two]");
    }

    [TestCase(0)]
    [TestCase(400)]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReachesTheEditor_ThatAButtonOpened(int delay)
    {
        var page = Open(
            $$"""
            <button onclick="setTimeout(() => {
                document.getElementById('a').hidden = false; document.getElementById('a').focus() }, {{delay}})">
            Reply</button><p><textarea id=a hidden></textarea>
            """);

        page.Click(page.Find("Button \"Reply\""));
        page.Expect("focus[a]");
        var typed = page.Type("one");

        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[one]");
    }

    [TestCase(500, "")]
    [TestCase(500, "aria-activedescendant=choice")]
    [TestCase(0, "aria-activedescendant=choice")]
    [PrivateDesktop(Desktop)]
    public void Keys_StayWithTheEditorOpenedByAButton(int delay, string highlight)
    {
        var page = Open(
            $$"""
            <button onclick="setTimeout(() => { a.hidden = false; a.focus() }, {{delay}})">Reply</button>
            <textarea id=a hidden aria-controls=list {{highlight}} oninput="b.focus()"></textarea>
            <ul id=list role=listbox><li role=option id=choice>Ada</li></ul>
            <button id=b onclick="this.id = 'pressed'">Delete</button>
            """);
        page.Click(page.Find("Button \"Reply\""));
        page.Expect("focus[a]");
        if (highlight.Length > 0)
        {
            page.Find("ListItem \"Ada\" selected");
        }

        Assert.That(page.Type("x"), Is.EqualTo(Sent));
        page.Expect("focus[b]");
        var pressed = page.Press("Enter");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(pressed, Does.StartWith(ToolErrors.ClickRequired));
        page.Expect("focus[b]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReplacesAParagraph_ThatIsNamedInsteadOfItsEditor()
    {
        var page = Open("<div id=a contenteditable role=textbox aria-label=Message><p>first</p><p>second</p></div>");
        var paragraph = page.Find("Text \"second\"");

        page.Click(paragraph, count: 3);
        var typed = page.Type("last", paragraph);

        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[firstlast]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void TypeText_ReachesAnEditor_InsideOfTheNamedField()
    {
        var page = Open(
            """
            <p>Write to Anna</p>
            <div role=textbox aria-label=Message style="height:300px" onclick="document.getElementById('a').focus()">
            <div id=a contenteditable role=textbox aria-label=Text></div></div>
            """);
        var message = page.Find("Edit \"Message\"");

        page.Type("one", message);
        var typed = page.Type(" two");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed, Is.EqualTo(Sent));
        page.Expect("a[one two]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Click_DoesNotHitASuggestionOfTheAddressBar_ThatCoversAControl()
    {
        var page = Open(
            "<button id=a aria-label=Save style='width:700px;height:80px' onclick='this.id = `saved`'></button>",
            hasAddressBar: true);
        var address = page.FindAddressBar();
        page.Type("localhost/shelf", page.Find(address));
        page.FindByName("Shelf");

        var (save, bookmark) = (page.Find("Button \"Save\""), page.FindByName("Third bookmark"));
        string[] covered = [page.Click(save), page.Click(bookmark)];
        string[] dismissed = [page.Click(page.Find(address)), page.Press("Escape")];
        Assert.That(dismissed, Is.All.EqualTo(Sent));
        var free = page.Click(page.Find("Button \"Save\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(covered, Is.All.StartWith(ToolErrors.Covered));
        Assert.That(free, Is.EqualTo(Sent));
        page.Expect("saved[");
    }

    [TestCase("<button style='width:300px;height:80px'>Save</button>", "role=option", "ListItem")]
    [TestCase("<iframe style='width:300px;height:80px' srcdoc='<button style=height:60px>Save'></iframe>", "", "Text")]
    [PrivateDesktop(Desktop)]
    public void Click_DoesNotHitAPartOfThePage_ThatCoversAControl(string control, string role, string cover)
    {
        var page = Open(
            $$"""
            {{control}}<div style="position:absolute;inset:0 0 auto 0;background:white" role=listbox>
            <div id=a {{role}} style="height:120px" onclick="this.textContent = 'picked'">Anna</div></div>
            """);
        page.Find($"{cover} \"Anna\"");

        var clicked = page.Click(page.Find("Button \"Save\""));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(clicked, Does.StartWith(ToolErrors.Covered));
        page.Expect("a[Anna]");
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Click_DoesNotGoThroughAnOpenDropdown()
    {
        var page = Open(
            """
            <select id=a aria-label=Fruit style="width:300px"><option>Apple<option>Banana<option>Cherry</select>
            <button style="display:block;width:300px;height:200px" onclick="document.getElementById('b').textContent++">
            Delete</button><p id=b>0</p>
            """);
        page.Click(page.Find("ComboBox \"Fruit\""));
        page.Call("wait_for", """{"condition":"new_window"}""");

        var refused = page.Click(page.Find("ListItem \"Banana\""));
        var advice = Regex.Match(refused, @"use window (\d+) at (-?\d+),(-?\d+)");
        Assert.That(advice.Success, Is.True, refused);
        var clicked = _desktop.Call(
            "click",
            $$"""{"window":{{advice.Groups[1]}},"x":{{advice.Groups[2]}},"y":{{advice.Groups[3]}}}""");

        Assert.That(clicked.Text, Is.EqualTo(Sent));
        page.Expect("a[Banana] b[0]");
    }

    private static void OpenSuggestions(BrowserPage page, int? name = null)
    {
        Assert.That(page.Type("ann", name), Is.EqualTo(Sent));
        var popup = page.Call("wait_for", """{"condition":"new_window"}""");
        Assert.That(popup.Error, Is.Null, popup.Text);
    }

    private BrowserPage Open(string body, bool hasAddressBar = false)
    {
        return _browser.Open(_desktop, body, hasAddressBar);
    }
}
