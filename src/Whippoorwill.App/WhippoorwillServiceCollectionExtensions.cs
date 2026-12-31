using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Whippoorwill.App;

internal static class WhippoorwillServiceCollectionExtensions
{
    internal static IServiceCollection AddWhippoorwill(this IServiceCollection services)
    {
        // Reserve stdout for protocol responses.
        return services
            .AddLogging(logging => logging
                .SetMinimumLevel(LogLevel.Warning)
                .AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace))
            .AddWhippoorwillCore(WhippoorwillEnvironment.Configure)
            .AddWhippoorwillWindows();
    }
}
