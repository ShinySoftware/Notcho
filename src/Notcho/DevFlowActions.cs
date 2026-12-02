#if DEBUG
using System.ComponentModel;
using Microsoft.Maui.DevFlow.Agent.Core;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho;

/// <summary>
/// Shortcuts for DevFlow automation in debug builds: the notch opens on hover, which automation can't do,
/// and pairing a phone needs the code the notch shows.
/// </summary>
public static class DevFlowActions
{
    static IServiceProvider Services => IPlatformApplication.Current!.Services;

    [DevFlowAction("open-notch-tab", Description = "Opens the notch's panel on a tab, pinned open")]
    public static Task OpenNotchTab([Description("The tab's name, e.g. Deck, Media, Timer")] string tab = "Deck")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            if (Enum.TryParse<NotchTab>(tab, true, out var which))
                Services.GetRequiredService<Notches>().OpenPinned(which);
        });

    [DevFlowAction("fold-notch", Description = "Folds the notch's panel away")]
    public static Task FoldNotch()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<Notches>().FoldAway());

    [DevFlowAction("deck-remote", Description = "Turns the deck's Remote on or off, and returns the pairing code and address")]
    public static async Task<string> DeckRemote([Description("True to turn Remote on, false to turn it off")] bool on = true)
    {
        var remote = Services.GetRequiredService<Services.Deck.DeckRemote>();
        await Services.GetRequiredService<IDispatcher>().DispatchAsync(() => on ? remote.TurnOnAsync() : remote.TurnOffAsync());
        return $"{remote.Status} {remote.Url} code {remote.PairingCode}";
    }

    [DevFlowAction("open-deck-settings", Description = "Opens Settings on the Deck category, with a key slot picked")]
    public static Task OpenDeckSettings([Description("The root folder's slot to pick, or -1 for none")] int slot = 0)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            SettingsPage.StartOnDeck(slot < 0 ? null : slot);
            Services.GetRequiredService<Notches>().OpenSettings?.Invoke();
            // The window keeps the page it was built with; a fresh one opens on the deck.
            foreach (var window in Application.Current!.Windows.Where(w => w.Page is SettingsPage))
                window.Page = Services.GetRequiredService<SettingsPage>();
        });

    [DevFlowAction("widget-sizes", Description = "Each desktop widget window's MAUI size, native frame and card size")]
    public static Task<string> WidgetSizes()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => String.Join(" | ", Application.Current!.Windows
            .Where(w => w.Title?.StartsWith("Notcho ", StringComparison.Ordinal) == true)
            .Select(w =>
            {
                var native = w.Handler?.PlatformView as AppKit.NSWindow;
                var card = (w.Page as ContentPage)?.Content is Layout { Children: [View first, ..] } ? first : null;
                return $"{w.Title}: maui {w.Width}x{w.Height} frame {native?.Frame.Height} layout {native?.ContentLayoutRect.Height} card y={card?.Y} h={card?.Height}";
            })));

    [DevFlowAction("convert-files", Description = "Adds files to the Converter tab, as a drop on the notch would, and opens it")]
    public static Task<string> ConvertFiles([Description("Full paths of the files to add")] string[] paths)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var converter = Services.GetRequiredService<Services.ConverterService>();
            converter.Add(paths);
            Services.GetRequiredService<Notches>().OpenPinned(NotchTab.Converter);
            return String.Join(" | ", converter.Items.Select(i => $"{i.Name}: {i.State} {i.Format} -> {String.Join(",", i.Targets.Select(t => t.Name))}"));
        });

    [DevFlowAction("converter-state", Description = "Each file on the Converter tab: its state, format, targets and output")]
    public static Task<string> ConverterState()
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => String.Join(" | ", Services.GetRequiredService<Services.ConverterService>().Items
            .Select(i => $"{i.Name}: {i.State} {i.Format} [{i.Details}] -> {String.Join(",", i.Targets.Select(t => t.Name))} target={i.Target?.Name} out={i.OutputPath} err={i.Error}")));

    [DevFlowAction("password-exclude", Description = "Sets the characters the Passwords tab leaves out, as the popup would, and returns the password and what's excluded")]
    public static Task<string> PasswordExclude([Description("Characters to leave out; empty to stop excluding")] string characters = "")
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() =>
        {
            var passwords = Services.GetRequiredService<Services.PasswordService>();
            passwords.SetExcluded(characters);
            var exhausted = String.Join(",", passwords.Rules.Where(r => passwords.IsExhausted(r.Class)).Select(r => r.Class));
            return $"excluded={passwords.Excluded} password={passwords.Password} length={passwords.Length} exhausted={exhausted}";
        });

    [DevFlowAction("deck-edit", Description = "Puts the notch's Deck tab in or out of edit mode")]
    public static Task DeckEdit([Description("True for edit mode")] bool editing = true)
        => Services.GetRequiredService<IDispatcher>().DispatchAsync(() => Services.GetRequiredService<DeckService>().SetNotchEditing(editing));
}
#endif
