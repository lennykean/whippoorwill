using System.Text.Json.Serialization;

using Whippoorwill.Abstractions;
using Whippoorwill.Core.Tools;

namespace Whippoorwill.Core;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    AllowDuplicateProperties = false,
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    Converters =
    [
        typeof(SnakeCaseEnumConverter<PointerButton>),
        typeof(SnakeCaseEnumConverter<WindowStateAction>),
        typeof(SnakeCaseEnumConverter<ClickHandler.ModifierKey>),
        typeof(SnakeCaseEnumConverter<ScrollHandler.ScrollDirection>),
        typeof(SnakeCaseEnumConverter<WaitForHandler.WaitCondition>)
    ])]
[JsonSerializable(typeof(BarrelRollHandler.BarrelRollRequest))]
[JsonSerializable(typeof(BatchHandler.BatchRequest))]
[JsonSerializable(typeof(ClickHandler.ClickRequest))]
[JsonSerializable(typeof(CopyRequest))]
[JsonSerializable(typeof(CutRequest))]
[JsonSerializable(typeof(DragHandler.DragRequest))]
[JsonSerializable(typeof(GetWindowStateHandler.GetWindowStateRequest))]
[JsonSerializable(typeof(InspectRegionHandler.InspectRegionRequest))]
[JsonSerializable(typeof(LaunchAppHandler.LaunchAppRequest))]
[JsonSerializable(typeof(ListWindowsHandler.ListWindowsRequest))]
[JsonSerializable(typeof(ManageWindowHandler.ManageWindowRequest))]
[JsonSerializable(typeof(MenuHandler.MenuRequest))]
[JsonSerializable(typeof(PlaceRequest))]
[JsonSerializable(typeof(PressKeyHandler.PressKeyRequest))]
[JsonSerializable(typeof(ScrollHandler.ScrollRequest))]
[JsonSerializable(typeof(SetValueHandler.SetValueRequest))]
[JsonSerializable(typeof(TypeTextHandler.TypeTextRequest))]
[JsonSerializable(typeof(WaitForHandler.WaitForRequest))]
internal sealed partial class ToolJsonContext : JsonSerializerContext
{
}
