using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Whippoorwill.Core;

internal sealed class SnakeCaseEnumConverter<T>()
    : JsonStringEnumConverter<T>(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false)
    where T : struct, Enum
{
}
