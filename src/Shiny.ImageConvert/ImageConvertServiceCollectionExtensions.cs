using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shiny.ImageConvert;

namespace Shiny;

public static class ImageConvertServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IImageConverter"/> as a singleton.
    /// </summary>
    public static IServiceCollection AddImageConvert(this IServiceCollection services)
    {
        services.TryAddSingleton<IImageConverter, ImageConverter>();
        return services;
    }
}
