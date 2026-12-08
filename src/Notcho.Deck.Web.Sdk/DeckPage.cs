using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Notcho.Deck.Web;

/// <summary>What a page library says about its page when it registers it (see <see cref="DeckPageServiceCollectionExtensions.AddDeckPage{TPage}"/>).</summary>
public sealed class DeckPageOptions
{
    /// <summary>On the wire, in localStorage and in <c>?page=</c>: lowercase, and never renamed once shipped.</summary>
    public string Id { get; set; } = "";

    /// <summary>Where the page sits in the bar, lowest first.</summary>
    public int Order { get; set; }

    /// <summary>The tab's name, in the phone's language: read when the bar draws, from the page's own strings.</summary>
    public Func<IServiceProvider, string>? Title { get; set; }

    /// <summary>
    /// The server modules the page talks to. The page is shown when any of them is, or always when there are none
    /// (Keys, which runs on the deck's own API).
    /// </summary>
    public IReadOnlyList<string> Modules { get; set; } = [];
}

/// <summary>A page of the phone app, as its library registered it.</summary>
public sealed class DeckPageInfo
{
    public DeckPageInfo(DeckPageOptions options, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type component)
    {
        this.Id = options.Id;
        this.Order = options.Order;
        this.Modules = options.Modules.ToArray();
        var title = options.Title;
        this.Title = title ?? (_ => options.Id);
        this.Component = component;
    }

    public string Id { get; }

    public int Order { get; }

    public Func<IServiceProvider, string> Title { get; }

    public IReadOnlyList<string> Modules { get; }

    /// <summary>The page's component, kept whole by the trimmer since only DynamicComponent ever names it.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
    public Type Component { get; }

    /// <summary>Whether phones see the page, given the modules the computer shows (null: it hasn't said, so all of them).</summary>
    public bool IsShown(IReadOnlyCollection<string>? shownModules)
        => shownModules == null || this.Modules.Count == 0 || this.Modules.Any(shownModules.Contains);
}

public static class DeckPageServiceCollectionExtensions
{
    /// <summary>
    /// Adds a page to the phone app: a page library's own AddFooPage calls this, and Notcho.Deck.Web's Program.cs calls
    /// that, one line per page.
    /// </summary>
    public static IServiceCollection AddDeckPage<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TPage>(this IServiceCollection services, Action<DeckPageOptions> configure)
        where TPage : IComponent
    {
        var options = new DeckPageOptions();
        configure(options);
        if (String.IsNullOrWhiteSpace(options.Id))
            throw new ArgumentException($"{typeof(TPage).Name} needs an id.", nameof(configure));

        services.TryAddSingleton<DeckPages>();
        services.AddSingleton(new DeckPageInfo(options, typeof(TPage)));
        return services;
    }

    /// <summary>The session, the device client and the SDK's own strings: once, in the phone app's Program.cs.</summary>
    public static IServiceCollection AddDeckSession(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        services.TryAddSingleton<DeckPages>();
        services.AddScoped<Services.DeckClient>();
        services.AddScoped<DeckSession>();
        return services;
    }
}
