using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// GNOME's Night Light (<c>org.gnome.settings-daemon.plugins.color</c>'s <c>night-light-enabled</c>) through GSettings,
/// as its own Settings switch turns it on and off. Supported only where that schema is installed (GNOME and the desktops
/// built on its settings daemon), looked up first, as GSettings ends the process for a schema that isn't there; other
/// desktops keep a night light of their own, or none (a Reason).
/// </summary>
[Singleton]
sealed class LinuxNightShift : INightShift
{
    const string Schema = "org.gnome.settings-daemon.plugins.color";
    const string Key = "night-light-enabled";

    readonly Gio.Settings? settings;

    public LinuxNightShift()
    {
        var source = Gio.SettingsSchemaSource.GetDefault();
        var schema = source?.Lookup(Schema, true);
        if (schema != null && schema.HasKey(Key))
            this.settings = Gio.Settings.New(Schema);
    }

    public bool IsSupported => this.settings != null;

    public bool IsOn => this.settings?.GetBoolean(Key) == true;

    public void Set(bool on) => this.settings?.SetBoolean(Key, on);
}
