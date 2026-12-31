using System;
using System.IO;

namespace Whippoorwill.Abstractions;

/// <summary>Shared default filesystem paths for Whippoorwill host state and configuration.</summary>
public static class WhippoorwillPaths
{
    /// <summary>Gets the per-user local application data directory (<c>%LocalAppData%\Whippoorwill</c>).</summary>
    public static string AppDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Whippoorwill");
}
