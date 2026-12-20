using System.Diagnostics.CodeAnalysis;
using Shiny.Maui.Controls.Desktop.Notch;

namespace Notcho.Services;

/// <summary>
/// A notch's own copy of the notch window's options, so how far from the top it sits can differ from display to display: a
/// plate that keeps the top of one display for itself (an app bar on Windows) moves that display's work area down, and
/// the notch, which the window places from there, has to go up by as much to stay at the very top.
/// </summary>
/// <param name="Options">This notch's options, or null where its own couldn't be made (and it isn't moved).</param>
public sealed record NotchTop(NotchWindowOptions? Options, double Margin)
{
    const string FactoryType = "Shiny.Maui.Controls.Desktop.Notch.DesktopNotchWindowFactory";
    const string FactoryAssembly = "Shiny.Maui.Controls.Desktop";

    /// <summary>
    /// A notch window with options of its own, copied from the shared ones, made by the package's own factory; the shared
    /// factory's window, and no options to move it by, if that factory isn't there.
    /// </summary>
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, FactoryType, FactoryAssembly)]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The factory's constructor is kept by the DynamicDependency above.")]
    [UnconditionalSuppressMessage("Trimming", "IL2057", Justification = "A constant type name, kept by the DynamicDependency above.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "A constant type name, kept by the DynamicDependency above.")]
    public static (INotchWindowService Window, NotchTop Top) Create(IServiceProvider services, INotchWindowFactory shared, string? displayId)
    {
        var options = services.GetService(typeof(NotchWindowOptions)) as NotchWindowOptions;
        var type = Type.GetType($"{FactoryType}, {FactoryAssembly}");
        if (options == null || type == null)
            return (shared.Create(displayId), new NotchTop(null, 0));
        var own = new NotchWindowOptions
        {
            UseHardwareNotch = options.UseHardwareNotch,
            TopMargin = options.TopMargin,
            CoverMenuBar = options.CoverMenuBar,
            MaxWidth = options.MaxWidth,
            MaxHeight = options.MaxHeight,
            MorphDuration = options.MorphDuration,
            JoinAllSpaces = options.JoinAllSpaces,
            Configure = options.Configure,
            WindowTitle = options.WindowTitle,
            UnnamedDisplayText = options.UnnamedDisplayText
        };
        try
        {
            var factory = (INotchWindowFactory)Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance(services, type, own);
            return (factory.Create(displayId), new NotchTop(own, options.TopMargin));
        }
        catch (Exception ex) when (ex is InvalidOperationException or MissingMethodException or InvalidCastException)
        {
            return (shared.Create(displayId), new NotchTop(null, 0));
        }
    }
}
