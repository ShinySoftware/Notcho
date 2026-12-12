using Microsoft.Extensions.DependencyInjection;
using Shiny;
using Notcho.Chips;
using Notcho.Pages;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Services;

/// <summary>
/// A page that shows Speech to Text's sections (the engine and its models) as part of its own, in place of Speech to
/// Text's page: Dictation's, wherever the head can dictate. Where none does (Linux), Speech to Text keeps a page of its own.
/// </summary>
public interface ISpeechSettingsHome
{
    /// <summary>The page shows the speech sections now (its feature runs on this head).</summary>
    bool HasSpeechSettings { get; }

    /// <summary>The page's id, for opening Settings on it.</summary>
    string PageId { get; }
}

/// <summary>
/// Where Speech to Text's settings are: the first page that takes them in, or Speech to Text's own. Everything that sends
/// people to them (the model download's badge, the notes that say a model is needed) asks here.
/// </summary>
[Singleton]
public sealed class SpeechSettingsPlace
{
    readonly IEnumerable<ISpeechSettingsHome> homes;

    public SpeechSettingsPlace(IEnumerable<ISpeechSettingsHome> homes) => this.homes = homes;

    /// <summary>The id of the page the engine and its models are on.</summary>
    public string PageId => this.homes.FirstOrDefault(h => h.HasSpeechSettings)?.PageId ?? SpeechPage.PageId;

    /// <summary>Speech to Text has a page of its own: no other page takes its sections in.</summary>
    public bool HasOwnPage => this.PageId == SpeechPage.PageId;
}

/// <summary>
/// Speech to Text's sections, for a page that shows them as part of its own (see <see cref="ISpeechSettingsHome"/>):
/// built, and listening for downloads while shown, just as on Speech to Text's page.
/// </summary>
public sealed class SpeechSettingsSections
{
    readonly SpeechPage page;

    public SpeechSettingsSections(IServiceProvider services) => this.page = services.GetRequiredService<SpeechPage>();

    /// <summary>The words Speech to Text's page is found by, for the page showing its sections.</summary>
    public string Keywords => this.page.Title + ", " + this.page.Keywords;

    public void Build(IList<TableSection> sections, SettingsPageHost host) => this.page.Build(sections, host);

    public void Appearing(SettingsPageHost host) => this.page.Appearing(host);

    public void Disappearing() => this.page.Disappearing();
}
