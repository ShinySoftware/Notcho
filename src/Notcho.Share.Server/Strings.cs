using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Notcho.Share.Server;

/// <summary>
/// A class's strings, for the generated FooLocalized wrappers: there's no container here. Each lookup reads
/// the current UI culture, which is the visitor's during a request and the computer's otherwise.
/// </summary>
static class Strings
{
    static readonly IStringLocalizerFactory Factory = new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance);

    public static IStringLocalizer<T> For<T>() => new StringLocalizer<T>(Factory);
}
