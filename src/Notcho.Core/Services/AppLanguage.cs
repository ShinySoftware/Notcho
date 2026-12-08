using System.Globalization;

namespace Notcho.Services;

/// <summary>
/// The languages Notcho is translated into, and putting the one picked in Settings in place before anything
/// is shown. Without a pick, the system's language is used where it's one of these, and English otherwise.
/// </summary>
public static class AppLanguage
{
    /// <summary>Each language by its code, named in itself: the SDK's list, which chips read too.</summary>
    public static IReadOnlyList<(string Code, string Name)> Supported => Languages.Supported;

    /// <summary>
    /// Makes <paramref name="code"/> the language (and the date and number formats) of every thread. Empty or
    /// unknown leaves the system's in place.
    /// </summary>
    public static void Apply(string code)
    {
        if (!Supported.Any(l => l.Code == code))
            return;

        var culture = CultureInfo.GetCultureInfo(code);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}

/// <summary>Applies the language from Settings once the container is built, before the app and its first window are made.</summary>
sealed class AppLanguageInitializer : IMauiInitializeService
{
    public void Initialize(IServiceProvider services) => AppLanguage.Apply(services.GetRequiredService<AppSettings>().Language);
}
