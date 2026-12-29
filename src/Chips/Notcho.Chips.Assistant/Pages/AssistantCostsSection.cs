using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// What the Assistant costs, on Settings ▸ Assistant: this month's tokens in and out for each service, as each reported
/// them on this computer, and an estimate only for a service the person gave a price; and the price boxes in a service's
/// own form, saved with it. Notcho has no prices of its own: an estimate is never a guess.
/// </summary>
sealed class AssistantCostsSection
{
    readonly AssistantSettings settings;
    readonly AssistantUsageLog log;
    readonly AssistantCostsSectionLocalized l;

    public AssistantCostsSection(AssistantSettings settings, AssistantUsageLog log, AssistantCostsSectionLocalized l)
    {
        this.settings = settings;
        this.log = log;
        this.l = l;
    }

    /// <summary>This month, a row per service used: its tokens and replies, then its estimate, or why there's none.</summary>
    public TableSection Build(IReadOnlyList<AiProvider> providers)
    {
        var section = Section(this.l.ThisMonth, this.l.ThisMonthFooter);
        var month = this.log.Month();
        if (month.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NothingYet, IsSelectable = false, TitleColor = Ui.Secondary });
            return section;
        }
        foreach (var used in month)
        {
            var provider = providers.FirstOrDefault(p => p.Id == used.ProviderId);
            var tokens = this.l.TokensFormat(AssistantCosts.Tokens(used.Input), AssistantCosts.Tokens(used.Output), used.Replies);
            section.Cells.Add(new LabelCell
            {
                Title = provider?.Name ?? this.l.Removed,
                Description = tokens + "\n" + this.CostOf(provider, used),
                IconSource = Ui.SymbolSource("chart.bar.fill", 16, Ui.Teal),
                IsSelectable = false
            });
        }
        return section;
    }

    string CostOf(AiProvider? provider, AssistantUsageEntry used)
    {
        if (provider == null)
            return this.l.NoPrice;
        if (!AssistantCosts.TakesPrice(provider.Kind))
            return this.l.Local;
        var estimate = AssistantCosts.Estimate(used.Input, used.Output, AssistantCosts.PriceOf(this.settings.AssistantPrices, provider.Id));
        return estimate is { } cost ? this.l.EstimateFormat(AssistantCosts.Cost(cost)) : this.l.NoPrice;
    }

    /// <summary>
    /// A service's prices per million tokens in and out, in its form, saved with the rest of it; a box left empty (or
    /// typed wrong) is 0, and both left empty take the price away, so there's no estimate rather than a made-up one.
    /// </summary>
    public void AddPriceFields(TableSection section, AiProvider provider, SettingsForm form)
    {
        if (!AssistantCosts.TakesPrice(provider.Kind))
            return;
        var price = AssistantCosts.PriceOf(this.settings.AssistantPrices, provider.Id);
        var input = price == null ? "" : AssistantCosts.FormatPrice(price.Input);
        var output = price == null ? "" : AssistantCosts.FormatPrice(price.Output);
        section.Cells.Add(form.Entry(provider.Id + ".price-in", this.l.PriceIn, input, this.l.PricePlaceholder, typed => this.SetPrice(provider.Id, typed, null)));
        section.Cells.Add(form.Entry(provider.Id + ".price-out", this.l.PriceOut, output, this.l.PricePlaceholder, typed => this.SetPrice(provider.Id, null, typed)));
    }

    /// <summary>One of a service's prices saved; the other kept as it was (0 where it had none, so one typed is enough).</summary>
    void SetPrice(string providerId, string? input, string? output)
    {
        var before = AssistantCosts.PriceOf(this.settings.AssistantPrices, providerId);
        var inPrice = input == null ? before?.Input : AssistantCosts.ParsePrice(input);
        var outPrice = output == null ? before?.Output : AssistantCosts.ParsePrice(output);
        var price = inPrice == null && outPrice == null ? null : new AssistantPrice(inPrice ?? 0, outPrice ?? 0);
        this.settings.AssistantPrices = AssistantCosts.WithPrice(this.settings.AssistantPrices, providerId, price);
    }
}
