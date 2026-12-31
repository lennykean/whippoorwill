using System.Text.Json;
using System.Text.Json.Serialization;

namespace Whippoorwill.Windows.Diagnostics;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(JsonlTraceSink.Entry))]
internal sealed partial class TraceJsonContext : JsonSerializerContext
{
}
