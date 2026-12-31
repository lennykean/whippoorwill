using System;
using System.IO;
using System.Text.Json;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Overlay;

internal sealed class FileCursorPositionStore : ICursorPositionStore
{
    private readonly string _path;

    public FileCursorPositionStore()
        : this(Path.Combine(WhippoorwillPaths.AppDataDirectory, "cursor-position.json"))
    {
    }

    internal FileCursorPositionStore(string path)
    {
        _path = path;
    }

    public CursorSnapshot? Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize(json, CursorJsonContext.Default.CursorSnapshot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException)
        {
            return null;
        }
    }

    public void Save(CursorSnapshot snapshot)
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temp = $"{_path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, CursorJsonContext.Default.CursorSnapshot));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Position persistence is optional. Input can continue.
        }
    }
}
