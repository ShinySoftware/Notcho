using System.Globalization;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The person's snippets: kept in the Clipboard chip's settings (so a backup has them), copied or pasted into the app in
/// front from the tab or a deck key, with their placeholders filled in; and text expansion, which watches what's typed in
/// any app (through the head's <see cref="ITypingWatcher"/>) and swaps a finished abbreviation for its snippet. Pasting
/// goes the way Dictation's does (<see cref="ITextInserter"/>), the clipboard put back afterwards.
/// </summary>
/// <remarks>
/// What's typed is only ever held in <see cref="TextExpander"/>'s short buffer, in memory: never stored, logged or sent.
/// Expansion is off until it's turned on, and isn't offered where the head can't watch typing (Linux).
/// </remarks>
[Singleton]
public sealed class SnippetService : IChipLifecycle
{
    /// <summary>The Clipboard tab's id, and Settings' snippets page.</summary>
    public const string TabId = "Clipboard";

    /// <summary>How long the notch is given to fold away before a paste from the tab, so the app in front has the keyboard again.</summary>
    static readonly TimeSpan FoldSettle = TimeSpan.FromMilliseconds(250);

    readonly ClipShareSettings settings;
    readonly ClipboardService clipboard;
    readonly IClipboardWatcher board;
    readonly ITextInserter? inserter;
    readonly IRemoteInput? input;
    readonly ITypingWatcher? typing;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly TimeProvider time;
    readonly TextExpander expander = new();
    /// <summary>A snippet is going in: keys seen meanwhile (Notcho's own among them) aren't fed to the expander.</summary>
    volatile bool expanding;
    bool watchingTyping;
    bool started;

    public SnippetService(
        ClipShareSettings settings,
        ClipboardService clipboard,
        IClipboardWatcher board,
        IEnumerable<ITextInserter> inserters,
        IEnumerable<IRemoteInput> inputs,
        IEnumerable<ITypingWatcher> typings,
        IDispatcher dispatcher,
        ILogger<SnippetService> logger,
        TimeProvider? time = null)
    {
        this.settings = settings;
        this.clipboard = clipboard;
        this.board = board;
        this.inserter = inserters.FirstOrDefault();
        this.input = inputs.FirstOrDefault(i => i.IsAvailable);
        this.typing = typings.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>The snippets, in the person's order.</summary>
    public IReadOnlyList<Snippet> Snippets => this.settings.Snippets;

    /// <summary>The Clipboard tab shows the snippets rather than the history. Not kept across a restart.</summary>
    public bool ShowingSnippets { get; private set; }

    /// <summary>Snippets can be pasted into the app in front here (macOS, Windows); elsewhere they're copied.</summary>
    public bool CanPaste => this.inserter != null;

    /// <summary>Text expansion can be offered here: the head watches typing and can press keys (macOS, Windows).</summary>
    public bool CanExpand => this.typing != null && this.inserter != null && this.input != null;

    /// <summary>Text expansion is turned on.</summary>
    public bool ExpansionOn => this.settings.ClipboardExpansion;

    public ExpansionTrigger Trigger => Enum.TryParse<ExpansionTrigger>(this.settings.ClipboardExpansionTrigger, out var t) ? t : ExpansionTrigger.Delimiter;

    /// <summary>The system lets Notcho see and press keys in other apps now.</summary>
    public bool IsTrusted => this.typing?.IsTrusted != false && this.inserter?.IsTrusted != false;

    /// <summary>Text expansion is on and watching what's typed.</summary>
    public bool IsExpanding => this.watchingTyping;

    /// <summary>The snippets, the tab's view of them, or expansion changed. On the main thread.</summary>
    public event EventHandler? Changed;

    public void RequestTrust() => this.typing?.RequestTrust();

    public Snippet? Find(string id) => this.Snippets.FirstOrDefault(s => s.Id == id);

    /// <summary>A deck key's snippet: by id, or else by name or abbreviation as typed into the key.</summary>
    public Snippet? FindForKey(string? text)
    {
        var wanted = (text ?? "").Trim();
        if (wanted.Length == 0)
            return null;
        var all = this.Snippets;
        return all.FirstOrDefault(s => s.Id == wanted)
            ?? all.FirstOrDefault(s => s.Title.Equals(wanted, StringComparison.CurrentCultureIgnoreCase))
            ?? all.FirstOrDefault(s => s.Abbreviation.Equals(wanted, StringComparison.CurrentCultureIgnoreCase));
    }

    public Task StartAsync(CancellationToken ct)
    {
        if (this.started)
            return Task.CompletedTask;
        this.started = true;
        this.settings.Changed += (_, name) => this.SettingChanged(name);
        this.FollowTyping();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        if (this.watchingTyping)
            this.typing?.Stop();
        this.watchingTyping = false;
        this.expander.Reset();
        return Task.CompletedTask;
    }

    void SettingChanged(string name)
    {
        if (name is not (nameof(ClipShareSettings.ClipboardSnippets) or nameof(ClipShareSettings.ClipboardExpansion) or nameof(ClipShareSettings.ClipboardExpansionTrigger)))
            return;
        this.FollowTyping();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Watches typing while expansion is on and there's an abbreviation to watch for, and stops when not; with the current
    /// snippets and trigger. Called again when Settings shows, as Accessibility may have been allowed since.
    /// </summary>
    public void FollowTyping()
    {
        if (this.typing == null || !this.started)
            return;
        var snippets = this.Snippets;
        this.expander.Use(snippets, this.Trigger);
        var wanted = this.CanExpand && this.ExpansionOn && snippets.Any(s => s.Abbreviation.Length > 0);
        if (wanted && !this.watchingTyping)
        {
            this.watchingTyping = this.typing.Start(this.OnTyped);
            if (!this.watchingTyping)
                this.logger.LogInformation("Clipboard: text expansion isn't allowed to watch typing yet");
        }
        else if (!wanted && this.watchingTyping)
        {
            this.typing.Stop();
            this.watchingTyping = false;
        }
    }

    public void SetExpansion(bool on) => this.settings.ClipboardExpansion = on;

    public void SetTrigger(ExpansionTrigger trigger) => this.settings.ClipboardExpansionTrigger = trigger.ToString();

    public void ShowSnippets(bool show)
    {
        if (this.ShowingSnippets == show)
            return;
        this.ShowingSnippets = show;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A new snippet at the end of the list, with a name to change; its id for Settings to open it.</summary>
    public Snippet Add(string name)
    {
        var snippet = Snippet.New(name);
        this.settings.Snippets = [.. this.Snippets, snippet];
        return snippet;
    }

    /// <summary>Changes one snippet; its id stays, and its abbreviation is cleaned as it's kept.</summary>
    public void Update(string id, Func<Snippet, Snippet> change)
        => this.settings.Snippets = [.. this.Snippets.Select(s => s.Id == id ? Kept(change(s), id) : s)];

    static Snippet Kept(Snippet changed, string id) => changed with { Id = id, Abbreviation = Snippet.CleanAbbreviation(changed.Abbreviation) };

    public void Remove(string id) => this.settings.Snippets = [.. this.Snippets.Where(s => s.Id != id)];

    /// <summary>Moves a snippet up (-1) or down (1) the list, as far as its ends.</summary>
    public void Move(string id, int by) => this.settings.Snippets = Moved(this.Snippets, id, by);

    /// <summary>The list with one snippet moved; unchanged when it isn't there.</summary>
    internal static IReadOnlyList<Snippet> Moved(IReadOnlyList<Snippet> all, string id, int by)
    {
        var list = all.ToList();
        var from = list.FindIndex(s => s.Id == id);
        if (from < 0)
            return all;
        var to = Math.Clamp(from + by, 0, list.Count - 1);
        var snippet = list[from];
        list.RemoveAt(from);
        list.Insert(to, snippet);
        return list;
    }

    /// <summary>Other snippets with the same abbreviation, which would fight over it: the first in the list wins.</summary>
    public IReadOnlyList<Snippet> SameAbbreviation(Snippet snippet)
        => snippet.Abbreviation.Length == 0 ? [] : this.Snippets.Where(s => s.Id != snippet.Id && s.Abbreviation.Equals(snippet.Abbreviation, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The snippet's text with its placeholders filled in now.</summary>
    public SnippetExpansion Expand(Snippet snippet)
    {
        var current = this.clipboard.Items.FirstOrDefault(i => i.Id == this.clipboard.CurrentId);
        var text = current is { IsImage: false } ? current.Text : null;
        return SnippetText.Expand(snippet.Text, this.time.GetLocalNow(), CultureInfo.CurrentCulture, text);
    }

    /// <summary>Puts the snippet on the clipboard, placeholders filled in ({cursor} has nowhere to go and is left out).</summary>
    public void Copy(Snippet snippet) => this.board.SetText(this.Expand(snippet).Text);

    /// <summary>
    /// Pastes the snippet into the app in front, as Dictation does, after <paramref name="settle"/> (the notch folding
    /// away); the caret then put at {cursor}. Where the system won't let Notcho type, it's left on the clipboard.
    /// </summary>
    public async Task<InsertResult> PasteAsync(Snippet snippet, TimeSpan settle = default)
    {
        if (this.inserter == null)
        {
            this.Copy(snippet);
            return InsertResult.LeftOnClipboard;
        }
        if (settle > TimeSpan.Zero)
            await Task.Delay(settle, this.time).ConfigureAwait(true);
        var expansion = this.Expand(snippet);
        return await this.InsertAsync(expansion.Text, expansion.CaretBack, 0).ConfigureAwait(true);
    }

    /// <summary>From the tab: the notch folds away first so the paste goes to the app that was in front.</summary>
    public Task<InsertResult> PasteFromNotchAsync(Snippet snippet) => this.PasteAsync(snippet, FoldSettle);

    /// <summary>
    /// A key typed in another app, on the tap's thread: fed to the expander, and a finished abbreviation swapped for its
    /// snippet on the main thread. True keeps the key that finished it from the app.
    /// </summary>
    bool OnTyped(TypedKey key)
    {
        if (this.expanding)
            return false;
        var match = this.expander.Feed(key);
        if (match == null)
            return false;
        this.expanding = true;
        this.dispatcher.Dispatch(() => _ = this.ExpandAsync(match));
        return true;
    }

    async Task ExpandAsync(ExpansionMatch match)
    {
        try
        {
            var expansion = this.Expand(match.Snippet);
            var text = SnippetText.InCase(expansion.Text, match.Case) + match.After;
            var back = expansion.CaretBack > 0 ? expansion.CaretBack + new StringInfo(match.After).LengthInTextElements : 0;
            await this.InsertAsync(text, back, match.Erase).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Never what was typed: only that it went wrong.
            this.logger.LogWarning(ex, "Clipboard: a snippet couldn't be expanded");
        }
        finally
        {
            this.expander.Reset();
            this.expanding = false;
        }
    }

    /// <summary>Backspaces over what's to go, the text pasted, then the caret moved back to where {cursor} was.</summary>
    async Task<InsertResult> InsertAsync(string text, int caretBack, int erase)
    {
        var input = this.input;
        if (erase > 0 && input != null && this.inserter!.IsTrusted)
        {
            var backspace = InputKeys.Find("Backspace")!;
            await Task.Run(() =>
            {
                foreach (var _ in Enumerable.Range(0, erase))
                    input.Key(backspace, []);
            }).ConfigureAwait(true);
        }
        var result = await this.inserter!.InsertAsync(text, InsertMethod.Paste, restoreClipboard: true).ConfigureAwait(true);
        if (result == InsertResult.Inserted && caretBack > 0 && input != null)
        {
            var left = InputKeys.Find("ArrowLeft")!;
            await Task.Run(() =>
            {
                foreach (var _ in Enumerable.Range(0, caretBack))
                    input.Key(left, []);
            }).ConfigureAwait(true);
        }
        return result;
    }
}
