using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
[NonParallelizable]
public sealed class MenuTests
{
    [Test]
    [PrivateDesktop]
    public void Menu_ListsAllItems()
    {
        using var desktop = new RealDesktop();
        var form = desktop.Show(new MenuForm());

        var list = desktop.Call(form, "menu");

        Assert.That(list.Text, Is.EqualTo(
            "File > Save & As... (Ctrl+S)\nFile > Print disabled\nView > Zoom > Wrap on\n" +
            "Tools > Find...\nTools > Find\nOff > Wipe disabled"));
    }

    [TestCase("file>save & as", null, MenuForm.SaveCommand)]
    [TestCase("File > Save & As...", null, MenuForm.SaveCommand)]
    [TestCase("Tools > Find", null, MenuForm.FindCommand)]
    [TestCase("File > Print", ToolErrors.UnsupportedAction)]
    [TestCase("Off > Wipe", ToolErrors.UnsupportedAction)]
    [TestCase("File > Fly", ToolErrors.InvalidArguments)]
    [PrivateDesktop]
    public void Menu_TellsTheProgram_WhenTheItemCanBeChosen(string item, string? expected, params int[] commands)
    {
        using var desktop = new RealDesktop();
        var form = desktop.Show(new MenuForm());
        desktop.Show();

        var result = desktop.Call(form, "menu", $$"""{"item":"{{item}}"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(expected));
        Assert.That(form.Commands, Is.EqualTo(commands));
    }

    [Test]
    [PrivateDesktop]
    public void Menu_SaysSo_WhenTheWindowHasNoMenuBar()
    {
        using var desktop = new RealDesktop();
        var form = desktop.Show();

        Assert.That(desktop.Call(form, "menu").Error, Is.EqualTo(ToolErrors.UnsupportedAction));
    }
}
