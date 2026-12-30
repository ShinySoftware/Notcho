using System.Text.Json.Nodes;
using Notcho.Services;
using Shiny.Controls.AgentUI;

namespace Notcho.Views;

/// <summary>
/// The card in the conversation that asks the person before a tool set to Ask first runs (Settings ▸ Assistant ▸ Tools):
/// what it will do and what it was given, with Allow and Don't, and once answered how it went. Only these buttons answer
/// it (<see cref="AssistantApprovals.Answer"/>), never the model. Everything is made once and restyled in place as the
/// ask's state changes, whether the AgentView binds the card again or the ask is answered while it shows.
/// </summary>
sealed class AssistantApprovalCard : ContentView
{
    readonly AssistantApprovals approvals;
    readonly AssistantTabLocalized l;
    readonly Label heading;
    readonly Label title;
    readonly Label detail;
    readonly Label note;
    readonly Label outcome;
    readonly HorizontalStackLayout buttons;
    string? id;
    AssistantApprovalState shown = AssistantApprovalState.Asking;

    public AssistantApprovalCard(AssistantApprovals approvals, AssistantTabLocalized l)
    {
        this.approvals = approvals;
        this.l = l;
        this.heading = Ui.Label(l.ApprovalAsking, 12, bold: true, color: Ui.Orange);
        this.title = Ui.Label("", 14, bold: true);
        this.title.MaxLines = 2;
        this.title.LineBreakMode = LineBreakMode.WordWrap;
        this.detail = Ui.Label("", 12, color: Ui.Secondary);
        this.detail.MaxLines = 6;
        this.detail.LineBreakMode = LineBreakMode.WordWrap;
        this.note = Ui.Label(l.ApprovalNote, 11, color: Ui.Tertiary);
        this.outcome = Ui.Label("", 12, bold: true, color: Ui.Secondary);
        this.buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Chip(l.ApprovalAllow, () => this.Answer(true), selected: true, tint: Ui.Green, symbol: "checkmark", id: "Assistant approval allow").Named("assistant.approval.allow"),
                Ui.Chip(l.ApprovalDont, () => this.Answer(false), symbol: "xmark", id: "Assistant approval dont").Named("assistant.approval.dont")
            }
        };
        this.Content = Ui.Card(new VerticalStackLayout
        {
            Spacing = 6,
            Children = { this.heading, this.title, this.detail, this.buttons, this.outcome, this.note }
        }, wash: Ui.Orange);
        this.Loaded += (_, _) => this.approvals.Changed += this.OnChanged;
        this.Unloaded += (_, _) => this.approvals.Changed -= this.OnChanged;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (this.BindingContext is not AgentActivityItem { Content: JsonObject content })
            return;
        this.id = content["id"]?.GetValue<string>();
        this.title.Text = content["title"]?.GetValue<string>() ?? "";
        var detail = content["detail"]?.GetValue<string>() ?? "";
        this.detail.Text = detail;
        this.detail.IsVisible = detail.Length > 0;
        var stated = Enum.TryParse<AssistantApprovalState>(content["state"]?.GetValue<string>(), out var state) ? state : AssistantApprovalState.Asking;
        // What the service knows wins: a card drawn again after the answer, or one whose run has gone (nobody waiting now).
        this.Restyle(this.id == null ? AssistantApprovalState.Stopped : this.approvals.StateOf(this.id) ?? (stated == AssistantApprovalState.Asking ? AssistantApprovalState.Stopped : stated));
    }

    void OnChanged(object? sender, string changed)
    {
        if (changed == this.id && this.approvals.StateOf(changed) is { } state)
            this.Dispatcher.Dispatch(() => this.Restyle(state));
    }

    void Answer(bool allowed)
    {
        if (this.id == null || this.shown != AssistantApprovalState.Asking)
            return;
        this.approvals.Answer(this.id, allowed);
    }

    /// <summary>The buttons while it asks; afterwards a line saying how it went, in place of them.</summary>
    void Restyle(AssistantApprovalState state)
    {
        this.shown = state;
        var asking = state == AssistantApprovalState.Asking;
        this.buttons.IsVisible = asking;
        this.heading.IsVisible = asking;
        this.outcome.IsVisible = !asking;
        this.outcome.Text = state switch
        {
            AssistantApprovalState.Allowed => this.l.ApprovalAllowed,
            AssistantApprovalState.TimedOut => this.l.ApprovalTimedOut,
            AssistantApprovalState.Stopped => this.l.ApprovalStopped,
            _ => this.l.ApprovalDeclined
        };
        this.outcome.TextColor = state == AssistantApprovalState.Allowed ? Ui.Green : Ui.Secondary;
    }
}
