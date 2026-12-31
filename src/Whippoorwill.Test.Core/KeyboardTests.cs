using System.Drawing;
using System.Linq;
using System.Windows.Forms;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
[NonParallelizable]
public sealed class KeyboardTests
{
    [TestCase("type_text")]
    [TestCase("paste")]
    [PrivateDesktop]
    public void TextInput_NeverActivatesAButton(string tool)
    {
        using var desktop = new RealDesktop();
        var button = new Button { Text = "Delete", Bounds = new Rectangle(10, 10, 100, 40) };
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        var form = desktop.Show(button);
        desktop.Show();
        desktop.Call("copy", """{"text":"hello"}""");
        var result = tool == "paste"
            ? desktop.Call(form, tool, """{"x":45,"y":25}""")
            : desktop.Call(form, tool, """{"x":45,"y":25,"text":"hello"}""");
        var before = clicks;
        desktop.Call(form, "click", """{"x":45,"y":25}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.UnsupportedInput));
        Assert.That(before, Is.Zero);
        Assert.That(clicks, Is.EqualTo(1));
    }

    [Test]
    [PrivateDesktop]
    public void TypeText_KeepsTheOrder_WhenTheWindowIsBusy()
    {
        using var desktop = new RealDesktop();
        var target = desktop.Show(new RecordingForm());
        desktop.Show();
        desktop.Call(target, "click", """{"x":50,"y":50}""");
        target.Input.Clear();

        // Delay message processing until all characters are queued.
        const string text = "https://example.invalid/Path?q=123&b=ok";
        var typed = desktop.Call(target, "type_text", $$"""{"text":"{{text}}"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed.Text, Is.EqualTo("sent"));
        Assert.That(string.Concat(target.Input.Select(name => name[^1])), Is.EqualTo(text));
    }

    [Test]
    [PrivateDesktop]
    public void TypeText_InsertsAtTheSelectionOfAnEditField_AsOneStep()
    {
        using var desktop = new RealDesktop();
        var edit = CreateEdit("Bird");
        var form = desktop.Show(edit);
        desktop.Show();
        desktop.Call(form, "click", """{"x":45,"y":26}""");
        edit.Select(1, 2);

        var typed = desktop.Call(form, "type_text", """{"text":"a/b!"}""");
        var inserted = edit.Text;
        var undone = desktop.Call(form, "press_key", """{"key":"Ctrl+Z"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new[] { typed.Error, undone.Error }, Is.All.Null);
        Assert.That((inserted, edit.Text), Is.EqualTo(("Ba/b!d", "Bird")));
    }

    [TestCase(0, "Bird")]
    [TestCase(2, "nestrd")]
    [PrivateDesktop]
    public void TypeText_NeverCutsTheTextOff_WhenTheFieldHasALimit(int selected, string expected)
    {
        using var desktop = new RealDesktop();
        var edit = CreateEdit("Bird");
        edit.MaxLength = 6;
        var form = desktop.Show(edit);
        desktop.Show();
        desktop.Call(form, "click", """{"x":45,"y":26}""");
        edit.Select(0, selected);

        var typed = desktop.Call(form, "type_text", """{"text":"nest"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(edit.Text, Is.EqualTo(expected));
        Assert.That(typed.Error, Is.EqualTo(selected == 0 ? ToolErrors.InvalidText : null));
    }

    [Test]
    [PrivateDesktop]
    public void TypeText_KeepsTheSelection_WhenTheSameFieldMoves()
    {
        using var desktop = new RealDesktop();
        var field = CreateEdit("Bern");
        field.AccessibleName = "City";
        var form = desktop.Show(field);
        desktop.Show();
        var index = desktop.Call(form, "get_window_state").FindIndex("Edit \"City\"");
        desktop.Call(form, "click", $$"""{"element_index":{{index}}}""");
        desktop.Call(form, "press_key", """{"key":"Ctrl+A"}""");
        var previous = field.Bounds;
        field.Top = 100;
        form.Controls.Add(new Button { Text = "Delete", Bounds = previous });
        Application.DoEvents();
        Assert.That(field.SelectedText, Is.EqualTo("Bern"));

        var typed = desktop.Call(form, "type_text", $$"""{"element_index":{{index}},"text":"Paris"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(typed.Error, Is.Null);
        Assert.That(field.Text, Is.EqualTo("Paris"));
    }

    [Test]
    [PrivateDesktop]
    public void TypeText_FindsTheRightField_WhenTheFieldsChangePlaces()
    {
        using var desktop = new RealDesktop();
        var (city, street) = (CreateEdit(string.Empty), CreateEdit(string.Empty));
        (city.AccessibleName, street.AccessibleName, street.Top) = ("City", "Street", 100);
        var form = desktop.Show(city, street);
        desktop.Show();
        var before = desktop.Call(form, "get_window_state");
        desktop.Call(form, "click", $$"""{"element_index":{{before.FindIndex("Edit \"City\"")}}}""");

        (city.Top, street.Top) = (street.Top, city.Top);
        Application.DoEvents();
        var after = desktop.Call(form, "get_window_state");
        desktop.Call(form, "type_text", $$"""{"element_index":{{after.FindIndex("Edit \"Street\"")}},"text":"Main"}""");
        desktop.Call(form, "type_text", $$"""{"element_index":{{after.FindIndex("Edit \"Street\"")}},"text":" St"}""");

        Assert.That((city.Text, street.Text), Is.EqualTo((string.Empty, "Main St")));
    }

    [Test]
    [PrivateDesktop]
    public void Click_SelectsTheTextOfAnEditField_AfterItsOwnClicks()
    {
        using var desktop = new RealDesktop(pumpDuringDelays: true);
        var edit = CreateEdit("Bird");
        var form = desktop.Show(edit);
        desktop.Show();

        desktop.Call(form, "click", """{"x":45,"y":26,"click_count":3}""");

        Assert.That(edit.SelectedText, Is.EqualTo("Bird"));
    }

    [Test]
    [PrivateDesktop]
    public void PressKey_SaysSo_WhenThereIsNothingToUndo()
    {
        using var desktop = new RealDesktop();
        var form = desktop.Show(CreateEdit(string.Empty));
        desktop.Show();
        desktop.Call(form, "click", """{"x":45,"y":26}""");

        var result = desktop.Call(form, "press_key", """{"key":"Ctrl+Z"}""");

        Assert.That(result.Text, Is.EqualTo("unsupported_action: There is nothing to undo."));
    }

    [Test]
    [PrivateDesktop]
    public void SetValue_CountsAsTyping_AndRespectsTheField()
    {
        using var desktop = new RealDesktop();
        using var notes = new TextBox { Multiline = true, Text = "old", Bounds = new Rectangle(10, 10, 200, 80) };
        using var code = new TextBox { MaxLength = 3, Text = "old", Bounds = new Rectangle(10, 120, 200, 28) };
        var changes = 0;
        notes.TextChanged += (_, _) => changes++;
        var form = desktop.Show(notes, code);
        var look = desktop.Call(form, "get_window_state");
        var (first, second) = (look.FindIndex("Edit", 0), look.FindIndex("Edit", 1));

        var set = desktop.Call(form, "set_value", $$"""{"element_index":{{first}},"value":"a\nb"}""");
        var tooLong = desktop.Call(form, "set_value", $$"""{"element_index":{{second}},"value":"long"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(set.Text, Is.EqualTo("sent"));
        Assert.That((notes.Text, changes > 0), Is.EqualTo(("a\r\nb", true)));
        Assert.That(tooLong.Error, Is.EqualTo(ToolErrors.InvalidText));
        Assert.That(code.Text, Is.EqualTo("old"));
    }

    [Test]
    [PrivateDesktop]
    public void TypeText_GoesToTheFieldOfItsWindow_WhenAnAgentWorksInSeveral()
    {
        using var desktop = new RealDesktop();
        var edits = new[] { CreateEdit(string.Empty), CreateEdit(string.Empty) };
        var forms = edits.Select(edit => desktop.Show(edit)).ToArray();

        foreach (var form in forms)
        {
            desktop.Call(form, "click", """{"x":45,"y":26}""");
        }

        desktop.Call(forms[0], "type_text", """{"text":"alpha"}""");
        desktop.Call(forms[1], "type_text", """{"text":"beta"}""");

        Assert.That(edits.Select(edit => edit.Text), Is.EqualTo(new[] { "alpha", "beta" }));
    }

    [Test]
    [PrivateDesktop]
    public void PressKey_KeepsTheField_WhenTheKeyIsNotPossible()
    {
        using var desktop = new RealDesktop();
        var edit = CreateEdit("Birds");
        var form = desktop.Show(edit);
        desktop.Call(form, "click", """{"x":45,"y":26}""");
        edit.Select(5, 0);

        var chord = desktop.Call(form, "press_key", """{"key":"Ctrl+S"}""");
        var key = desktop.Call(form, "press_key", """{"key":"Backspace"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new[] { chord.Error, key.Error }, Is.EqualTo(new[] { ToolErrors.UnsupportedKey, null }));
        Assert.That(edit.Text, Is.EqualTo("Bird"));
    }

    [Test]
    [PrivateDesktop]
    public void SetValue_OnlyChangesWritableEditFields()
    {
        using var desktop = new RealDesktop();
        TextBox[] boxes =
        [
            new() { Name = "writable", Text = "old" },
            new() { Name = "moving", Text = "old", Top = 40 },
            new() { Name = "readOnly", Text = "old", Top = 80, ReadOnly = true },
            new() { Name = "password", Text = "old", Top = 120, UseSystemPasswordChar = true }
        ];
        var form = desktop.Show(boxes);
        var look = desktop.Call(form, "get_window_state", """{"include_screenshot":false}""");
        boxes[1].Left += 50;

        var errors = boxes.Select(box => desktop.Call(
            form,
            "set_value",
            $$"""{"element_index":{{look.FindIndex($"Edit #\"{box.Name}\"")}},"value":"new"}""").Error);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(
            errors, Is.EqualTo(new[] { null, null, ToolErrors.UnsupportedInput, ToolErrors.UnsupportedInput }));
        Assert.That(boxes.Select(box => box.Text), Is.EqualTo(new[] { "new", "new", "old", "old" }));
    }

    [Test]
    [PrivateDesktop]
    public void PrivateClipboard_MovesTextOfEditFields()
    {
        using var desktop = new RealDesktop();
        var edit = CreateEdit("Hello world");
        edit.Multiline = true;
        var form = desktop.Show(edit);
        desktop.Call(form, "click", """{"x":60,"y":26}""");
        desktop.Call(form, "press_key", """{"key":"Ctrl+A"}""");

        var copied = desktop.Call(form, "copy");
        var cut = desktop.Call(form, "cut");
        var afterCut = edit.Text;
        desktop.Call("copy", """{"text":"Line 1\nLine 2"}""");
        var pasted = desktop.Call(form, "paste");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(copied.Text, Is.EqualTo("copied \"Hello world\""));
        Assert.That(cut.Text, Is.EqualTo("cut \"Hello world\""));
        Assert.That(afterCut, Is.Empty);
        Assert.That(pasted.Text, Is.EqualTo("sent"));
        Assert.That(edit.Text, Is.EqualTo("Line 1\r\nLine 2"));
    }

    [Test]
    [PrivateDesktop]
    public void ReadOnlyField_RejectsInput_ButItsTextCanBeCopied()
    {
        using var desktop = new RealDesktop();
        var edit = CreateEdit("fixed");
        edit.ReadOnly = true;
        var form = desktop.Show(edit);
        desktop.Call(form, "click", """{"x":45,"y":26}""");

        var typed = desktop.Call(form, "type_text", """{"text":"x"}""");
        var undone = desktop.Call(form, "press_key", """{"key":"Ctrl+Z"}""");
        desktop.Call(form, "press_key", """{"key":"Ctrl+A"}""");
        var copied = desktop.Call(form, "copy");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new[] { typed.Error, undone.Error }, Is.All.EqualTo(ToolErrors.UnsupportedInput));
        Assert.That(copied.Text, Is.EqualTo("copied \"fixed\""));
    }

    [Test]
    [PrivateDesktop]
    public void Copy_ReadsTheSelectionOfARichTextBox()
    {
        using var desktop = new RealDesktop();
        var rich = new RichTextBox { Text = "alpha beta", Dock = DockStyle.Fill };
        var form = desktop.Show(rich);
        desktop.Call(form, "click", """{"x":50,"y":50}""");

        rich.Select(0, 0);
        var nothing = desktop.Call(form, "copy");
        rich.Select(6, 4);
        var selected = desktop.Call(form, "copy");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(nothing.Error, Is.EqualTo(ToolErrors.SelectionEmpty));
        Assert.That(selected.Text, Is.EqualTo("copied \"beta\""));
    }

    [Test]
    [PrivateDesktop]
    public void Copy_SkipsPasswordFields()
    {
        using var desktop = new RealDesktop();
        var password = new TextBox { Text = "secret", UseSystemPasswordChar = true };
        var form = desktop.Show(password);
        password.SelectAll();
        desktop.Call(form, "click", """{"x":50,"y":100}""");

        Assert.That(desktop.Call(form, "copy").Error, Is.EqualTo(ToolErrors.UnsupportedAction));
    }

    private static TextBox CreateEdit(string text)
    {
        return new TextBox { Text = text, Bounds = new Rectangle(20, 20, 180, 28) };
    }
}
