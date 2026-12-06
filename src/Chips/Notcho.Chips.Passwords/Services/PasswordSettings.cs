using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Passwords's settings, under the names they always had.</summary>
public sealed class PasswordSettings : ChipSettings
{

    /// <summary>The Passwords tab's options, as last left. The passwords themselves are never kept.</summary>
    public int PasswordLength
    {
        get => (int)this.Double(nameof(this.PasswordLength), 20);
        set => this.Set(nameof(this.PasswordLength), (double)Math.Clamp(value, PasswordService.MinLength, PasswordService.MaxLength), notify: false);
    }

    public bool PasswordAvoidLookAlikes
    {
        get => this.Bool(nameof(this.PasswordAvoidLookAlikes), false);
        set => this.Set(nameof(this.PasswordAvoidLookAlikes), value, notify: false);
    }

    /// <summary>Characters the Passwords tab never uses, whatever kinds are turned on.</summary>
    public string PasswordExcluded
    {
        get => this.Text(nameof(this.PasswordExcluded)) ?? "";
        set => this.Set(nameof(this.PasswordExcluded), value, notify: false);
    }

    public bool PasswordUppercase
    {
        get => this.Bool(nameof(this.PasswordUppercase), true);
        set => this.Set(nameof(this.PasswordUppercase), value, notify: false);
    }

    public bool PasswordLowercase
    {
        get => this.Bool(nameof(this.PasswordLowercase), true);
        set => this.Set(nameof(this.PasswordLowercase), value, notify: false);
    }

    public bool PasswordDigits
    {
        get => this.Bool(nameof(this.PasswordDigits), true);
        set => this.Set(nameof(this.PasswordDigits), value, notify: false);
    }

    public bool PasswordSymbols
    {
        get => this.Bool(nameof(this.PasswordSymbols), true);
        set => this.Set(nameof(this.PasswordSymbols), value, notify: false);
    }

    public int PasswordUppercaseMin
    {
        get => (int)this.Double(nameof(this.PasswordUppercaseMin), 1);
        set => this.Set(nameof(this.PasswordUppercaseMin), (double)Math.Clamp(value, 0, PasswordService.MaxCount), notify: false);
    }

    public int PasswordLowercaseMin
    {
        get => (int)this.Double(nameof(this.PasswordLowercaseMin), 1);
        set => this.Set(nameof(this.PasswordLowercaseMin), (double)Math.Clamp(value, 0, PasswordService.MaxCount), notify: false);
    }

    public int PasswordDigitsMin
    {
        get => (int)this.Double(nameof(this.PasswordDigitsMin), 1);
        set => this.Set(nameof(this.PasswordDigitsMin), (double)Math.Clamp(value, 0, PasswordService.MaxCount), notify: false);
    }

    public int PasswordSymbolsMin
    {
        get => (int)this.Double(nameof(this.PasswordSymbolsMin), 1);
        set => this.Set(nameof(this.PasswordSymbolsMin), (double)Math.Clamp(value, 0, PasswordService.MaxCount), notify: false);
    }

    // Each kind's count is "exactly" rather than "at least".
    public bool PasswordUppercaseExact
    {
        get => this.Bool(nameof(this.PasswordUppercaseExact), false);
        set => this.Set(nameof(this.PasswordUppercaseExact), value, notify: false);
    }

    public bool PasswordLowercaseExact
    {
        get => this.Bool(nameof(this.PasswordLowercaseExact), false);
        set => this.Set(nameof(this.PasswordLowercaseExact), value, notify: false);
    }

    public bool PasswordDigitsExact
    {
        get => this.Bool(nameof(this.PasswordDigitsExact), false);
        set => this.Set(nameof(this.PasswordDigitsExact), value, notify: false);
    }

    public bool PasswordSymbolsExact
    {
        get => this.Bool(nameof(this.PasswordSymbolsExact), false);
        set => this.Set(nameof(this.PasswordSymbolsExact), value, notify: false);
    }
}
