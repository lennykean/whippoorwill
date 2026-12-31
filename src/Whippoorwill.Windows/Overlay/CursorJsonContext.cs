using System.Text.Json.Serialization;

namespace Whippoorwill.Windows.Overlay;

/// <summary>Cursor state shared across versions. Serialized property names must remain stable.</summary>
[JsonSerializable(typeof(CursorSnapshot))]
[JsonSerializable(typeof(FileCursorSessionRegistry.SessionRecord))]
internal sealed partial class CursorJsonContext : JsonSerializerContext
{
}
