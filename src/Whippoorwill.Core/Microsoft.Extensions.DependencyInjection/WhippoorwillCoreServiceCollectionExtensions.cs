using System;

using Microsoft.Extensions.DependencyInjection.Extensions;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;
using Whippoorwill.Core.Tools;

#pragma warning disable IDE0130
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130

/// <summary>Registers the transport-independent computer-use engine.</summary>
public static class WhippoorwillCoreServiceCollectionExtensions
{
    /// <summary>Registers the tools and their shared services. The host supplies the desktop implementation.</summary>
    public static IServiceCollection AddWhippoorwillCore(
        this IServiceCollection services,
        Action<WhippoorwillOptions>? configure = null)
    {
        services.AddOptions<WhippoorwillOptions>();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ISessionContext, SessionContext>();
        services.TryAddSingleton<PrivateClipboard>();
        services.TryAddSingleton<SystemClipboard>();
        services.TryAddSingleton<FrameStore>();
        services.TryAddSingleton<InputGate>();
        services.TryAddSingleton<WindowResolver>();
        services.TryAddSingleton<TargetResolver>();
        services.TryAddSingleton<FieldInput>();
        services.TryAddSingleton<RegionViewService>();

        services.AddSingleton<IToolHandler, LaunchAppHandler>();
        services.AddSingleton<IToolHandler, ListWindowsHandler>();
        services.AddSingleton<IToolHandler, GetWindowStateHandler>();
        services.AddSingleton<IToolHandler, InspectRegionHandler>();
        services.AddSingleton<IToolHandler, ManageWindowHandler>();
        services.AddSingleton<IToolHandler, MenuHandler>();
        services.AddSingleton<IToolHandler, ClickHandler>();
        services.AddSingleton<IToolHandler, DragHandler>();
        services.AddSingleton<IToolHandler, ScrollHandler>();
        services.AddSingleton<IToolHandler, HoverHandler>();
        services.AddSingleton<IToolHandler, TypeTextHandler>();
        services.AddSingleton<IToolHandler, PressKeyHandler>();
        services.AddSingleton<IToolHandler, SetValueHandler>();
        services.AddSingleton<IToolHandler, CopyHandler<PrivateClipboard>>();
        services.AddSingleton<IToolHandler, CutHandler<PrivateClipboard>>();
        services.AddSingleton<IToolHandler, PasteHandler<PrivateClipboard>>();
        services.AddSingleton<IToolHandler, CopyHandler<SystemClipboard>>();
        services.AddSingleton<IToolHandler, CutHandler<SystemClipboard>>();
        services.AddSingleton<IToolHandler, PasteHandler<SystemClipboard>>();
        services.AddSingleton<IToolHandler, WaitForHandler>();
        services.AddSingleton<IToolHandler, BatchHandler>();
        services.AddSingleton<IToolHandler, BarrelRollHandler>();

        services.TryAddSingleton<IComputerUseEngine, ComputerUseEngine>();

        // Resolve the engine lazily to break the dependency cycle with the batch handler.
        services.TryAddSingleton(provider => new Lazy<IComputerUseEngine>(
            provider.GetRequiredService<IComputerUseEngine>));

        return services;
    }
}
