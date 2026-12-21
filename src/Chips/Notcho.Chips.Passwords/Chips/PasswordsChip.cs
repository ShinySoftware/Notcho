using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Passwords: made to the rules you set, copied straight away.</summary>
public sealed class PasswordsChip : NotchoChip
{
    public override string Id => "passwords";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddPasswordsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<PasswordSettings>();
        chip.Tab<PasswordTab>(t =>
        {
            t.Id = "Passwords";
            t.Symbol = "key.fill";
            t.Name = sp => sp.GetRequiredService<PasswordsChipLocalized>().Passwords;
            t.Keywords = sp => sp.GetRequiredService<PasswordsChipLocalized>().PasswordsKeywords;
            t.About = sp => sp.GetRequiredService<PasswordsChipLocalized>().PasswordsAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 3;
            t.StripByDefault = 9;
            t.RebuildOn<PasswordService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
    }
}
