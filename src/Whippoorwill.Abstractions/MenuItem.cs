namespace Whippoorwill.Abstractions;

/// <summary>Invokable command in a classic window menu.</summary>
/// <param name="Command">Menu command identifier.</param>
/// <param name="Path">Menu path such as <c>File &gt; Save</c>.</param>
/// <param name="Shortcut">Displayed keyboard shortcut, if present.</param>
/// <param name="Enabled">Whether the command is available.</param>
/// <param name="Checked">Whether the menu displays a check mark.</param>
public sealed record MenuItem(int Command, string Path, string? Shortcut, bool Enabled, bool Checked);
