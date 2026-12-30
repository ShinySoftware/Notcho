using Microsoft.Extensions.Logging;
using Microsoft.Extensions.AI;
using Notcho.Screen;
using Shiny.AiConversation;
using Shiny.AiConversation.AgUi;

namespace Notcho.Services;

/// <summary>
/// What every Assistant turn is given: who it is and where it runs, the time now, the tools of each chip's source that's
/// on and available (the writing ones only where they're allowed), and <c>render_ui</c> to draw A2UI surfaces in the
/// AgentView. All of it per turn rather than per session, so a switch changed in Settings or a permission given applies
/// from the next message of an open conversation.
/// </summary>
/// <remarks>Registered by Shiny.AiConversation (not [Singleton]), so it runs once per turn, not twice.</remarks>
public sealed class AssistantInterceptor(
    IEnumerable<IAiToolSource> sources,
    AssistantSettings settings,
    TimeProvider time,
    ILogger<AssistantInterceptor> logger) : ISessionInterceptor
{
    const string Persona =
        """
        You are the Assistant in Notcho, an app that lives in the notch and menu bar at the top of the user's computer
        screen (a Mac, a Windows PC or a Linux desktop). You answer in a small panel under the notch, so keep replies short
        and to the point; use Markdown lists or a table only when they make an answer clearer. Act on the user's behalf
        with your tools rather than telling them how to do it themselves. When a table, a form, a set of choices or a
        chart says it better than words, draw it with render_ui. If something you'd need isn't among your tools, say so
        plainly instead of guessing.
        """;

    /// <summary>With writing allowed: Settings says the Assistant confirms before it changes anything, and this is that.</summary>
    const string ConfirmChanges = "Before you create, change or delete anything with the {0} tools, say exactly what you'll do and ask the user to confirm with ask_user; only go ahead once they have.";

    const string ReadOnly = "You can only read with the {0} tools: you can't change anything there, so say so if asked to.";

    /// <summary>A source with writing tools that aren't allowed: the model says where the person allows them.</summary>
    const string WritingOff = "The {0} tools' changes aren't allowed, so you can only read with them: if asked to change something there, say so, and that the user can switch on Allow changes for {1} in Settings ▸ Assistant ▸ Tools.";

    /// <summary>A source switched on that can't be used now: the model says why, rather than that it has no such tools.</summary>
    const string NotNow = "The {0} tools ({1}) can't be used right now: {2} If the user asks for something they'd need, tell them that.";

    static readonly Lazy<AgUiRenderTool> RenderTool = new(() => new AgUiRenderTool(catalogInstructions: A2UICatalogPrompt.Build()));

    public Task OnBeforeTurn(TurnContext context)
    {
        context.SystemPrompts.Add(Persona);
        // The person's own instructions (Settings ▸ Assistant), straight after who the Assistant is.
        var own = AssistantPromptRules.InstructionsPrompt(settings.AssistantInstructions);
        if (own != null)
            context.SystemPrompts.Add(own);
        var now = time.GetLocalNow();
        context.SystemPrompts.Add($"It is now {now:dddd d MMMM yyyy, HH:mm} ({TimeZoneInfo.Local.Id}, UTC{now:zzz}). The user's language is {System.Globalization.CultureInfo.CurrentUICulture.EnglishName}.");

        var given = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (source, write) in Given(sources, settings))
            this.Give(context, source, write, given);
        foreach (var hint in Hints(sources, settings))
            context.SystemPrompts.Add(hint);

        context.AddTool(RenderTool.Value, AiToolFlags.Silent);
        return Task.CompletedTask;
    }

    /// <summary>The sources whose own turn ended hear of it: the screen's highlight and marks go.</summary>
    public Task OnAfterTurn(TurnContext context, AiTurnResult result)
    {
        foreach (var source in sources.OfType<ITurnAiToolSource>())
        {
            try
            {
                source.TurnEnded(context);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "A tool source couldn't hear its turn end");
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// The sources a turn is given, by id (so a name two chips' tools share always goes to the same one), and whether
    /// each one's writing tools are: those switched on (a source that starts off only once it's switched on, see
    /// <see cref="IAiToolSource.OnByDefault"/>) and available, writing where it has writing tools and they're allowed.
    /// </summary>
    internal static IReadOnlyList<(IAiToolSource Source, bool Write)> Given(IEnumerable<IAiToolSource> sources, AssistantSettings settings)
    {
        var write = settings.AssistantToolsWrite.ToHashSet();
        return sources
            .Where(s => settings.ToolsOn(s) && s.IsAvailable)
            .OrderBy(s => s.Id, StringComparer.Ordinal)
            .Select(s => (s, s.HasWriteTools && write.Contains(s.Id)))
            .ToList();
    }

    /// <summary>
    /// What the model is told of the sources it isn't given, so it can say how to get them rather than that it can't:
    /// one switched off says where it's switched on (<see cref="IAiToolSource.WhenOff"/>, only the sources that say
    /// it), and one switched on that can't be used now says why (<see cref="IAiToolSource.Unavailable"/>).
    /// </summary>
    internal static IReadOnlyList<string> Hints(IEnumerable<IAiToolSource> sources, AssistantSettings settings)
    {
        var hints = new List<string>();
        foreach (var source in sources.OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            try
            {
                var on = settings.ToolsOn(source);
                var hint = !on
                    ? source.WhenOff
                    : !source.IsAvailable && source.Unavailable is { } why
                        ? String.Format(System.Globalization.CultureInfo.InvariantCulture, NotNow, source.Name, source.Id, why)
                        : null;
                if (!String.IsNullOrWhiteSpace(hint))
                    hints.Add(hint);
            }
            catch (Exception)
            {
                // A source that can't say leaves the model without its hint, never the turn.
            }
        }
        return hints;
    }

    /// <summary>A source's tools and instructions; a tool another source already gave by its name is left out.</summary>
    void Give(TurnContext context, IAiToolSource source, bool write, HashSet<string> given)
    {
        try
        {
            var tools = (source is ITurnAiToolSource turn ? turn.GetTools(write, context) : source.GetTools(write)).ToList();
            foreach (var clash in tools.Where(t => given.Contains(t.Name)))
                logger.LogWarning("The {Source} tools' {Tool} has the name of one already given: left out", source.Id, clash.Name);
            foreach (var tool in tools.Where(t => given.Add(t.Name)))
                context.AddTool(tool);
            var instructions = source.Instructions ?? "";
            var rule = write ? ConfirmChanges : source.HasWriteTools ? WritingOff : ReadOnly;
            context.SystemPrompts.Add($"{instructions} {String.Format(System.Globalization.CultureInfo.InvariantCulture, rule, source.Id, source.Name)}".Trim());
        }
        catch (Exception ex)
        {
            // One chip's tools failing to build costs the conversation those tools, never the turn.
            logger.LogWarning(ex, "The {Source} tools couldn't be given", source.Id);
        }
    }
}
