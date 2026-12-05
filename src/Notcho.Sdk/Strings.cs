using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Notcho;

/// <summary>
/// A class's strings where there's no container to inject them from: static members, records and lists built
/// once (the tab names in <c>NotchTabInfo.All</c>). Everything made by the container takes its generated
/// FooLocalized as a constructor parameter instead.
/// </summary>
/// <example><code>static readonly PanelViewLocalized L = new(Strings.For&lt;PanelView&gt;());</code></example>
public static class Strings
{
    static readonly IStringLocalizerFactory Factory = new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance);

    /// <summary>
    /// <typeparamref name="T"/>'s strings. Each lookup reads the current language, so keeping the result
    /// is fine: the language is set once, before anything shows.
    /// </summary>
    public static IStringLocalizer<T> For<T>() => new StringLocalizer<T>(Factory);
}
