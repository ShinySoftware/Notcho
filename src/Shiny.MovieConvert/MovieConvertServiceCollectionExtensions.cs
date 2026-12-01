using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shiny.MovieConvert;

namespace Shiny;

public static class MovieConvertServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IMovieConverter"/> as a singleton.
    /// </summary>
    /// <param name="configureFfmpeg">ffmpeg location and encoder preset (desktop)</param>
    public static IServiceCollection AddMovieConvert(this IServiceCollection services, Action<FfmpegOptions>? configureFfmpeg = null)
    {
        var options = new FfmpegOptions();
        configureFfmpeg?.Invoke(options);
        services.TryAddSingleton<IMovieConverter>(_ => new MovieConverter(options));
        return services;
    }
}
