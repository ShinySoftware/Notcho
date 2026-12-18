using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Live captions on the closed notch while they're up: the bubble and the last few words, small, or what they're waiting for.
/// The words change in place each second (<see cref="CaptionsNotch"/>), never rebuilding the notch for every word.
/// </summary>
sealed class CaptionsItem : NotchItem
{
    readonly CaptionsService captions;
    readonly CaptionsItemLocalized l;

    public CaptionsItem(CaptionsService captions, IDispatcher dispatcher, CaptionsItemLocalized l)
    {
        this.captions = captions;
        this.l = l;
        captions.Changed += (_, _) => dispatcher.Dispatch(this.RaiseChanged);
    }

    public override string Id => "Captions";
    public override string Name => this.l.Captions;
    public override string Symbol => "captions.bubble";
    public override Color Color => Ui.Yellow;
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 58;
    public override bool IsAvailable => this.captions.IsSupported;

    public override string Key => this.captions.IsOn ? $"on|{this.captions.IsHearing}|{this.captions.Problem}" : "";

    public override PeekPart? Peek(PeekKit kit)
    {
        if (!this.captions.IsOn)
            return null;
        if (this.captions.Problem is { } problem)
        {
            var part = PeekKit.BadgePart("exclamationmark.triangle.fill", Ui.Orange, this.l.Captions, Ui.Orange);
            ToolTipProperties.SetText(part.View, problem);
            return part;
        }
        return kit.TickingBadge(this.Symbol, Ui.Yellow, this.Words, Ui.Text, widest: "MMMMMMMMMMMMMM");
    }

    /// <summary>The last words, or what captions are waiting for when there are none.</summary>
    string Words()
    {
        var latest = this.captions.Latest;
        if (latest.Length > 0)
            return latest;
        return this.captions.IsHearing ? this.l.Listening : this.l.Waiting;
    }
}

/// <summary>The closed notch's words tick each second while captions are up, and the badge comes and goes with them at once.</summary>
sealed class CaptionsNotch(CaptionsService captions) : NotchBehaviour
{
    public override void Attach(INotch notch)
        => this.On(h => captions.Changed += h, h => captions.Changed -= h, notch.RefreshPeek);

    public override bool NeedsSeconds(INotch notch) => captions.IsOn;
}
