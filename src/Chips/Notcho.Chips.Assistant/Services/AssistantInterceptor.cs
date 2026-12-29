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
            var rule = write ? ConfirmChanges : ReadOnly;
            context.SystemPrompts.Add($"{instructions} {String.Format(System.Globalization.CultureInfo.InvariantCulture, rule, source.Id)}".Trim());
        }
        catch (Exception ex)
        {
            // One chip's tools failing to build costs the conversation those tools, never the turn.
            logger.LogWarning(ex, "The {Source} tools couldn't be given", source.Id);
        }
    }
}
