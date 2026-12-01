using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shiny.DocumentConvert;

namespace Shiny;

public static class DocumentConvertServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IDocumentConverter"/> as a singleton.
    /// </summary>
    public static IServiceCollection AddDocumentConvert(this IServiceCollection services)
    {
        services.TryAddSingleton<IDocumentConverter, DocumentConverter>();
        return services;
    }
}
