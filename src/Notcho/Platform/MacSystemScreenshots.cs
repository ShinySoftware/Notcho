using Foundation;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The screenshot tool's <c>show-thumbnail</c> preference, in its own domain (<c>com.apple.screencapture</c>), as System
/// Settings' Screenshot options write it: absent is shown. Read each time, as the person may change it in the tool's own
/// options too; written and synchronised at once, so the next screenshot has it.
/// </summary>
[Singleton]
sealed class MacSystemScreenshots : ISystemScreenshots
{
    const string Domain = "com.apple.screencapture";
    const string Key = "show-thumbnail";

    public bool ShowsThumbnail
    {
        get
        {
            using var defaults = new NSUserDefaults(Domain, NSUserDefaultsType.SuiteName);
            return defaults[Key] is not NSNumber number || number.BoolValue;
        }
        set
        {
            using var defaults = new NSUserDefaults(Domain, NSUserDefaultsType.SuiteName);
            if (value)
                defaults.RemoveObject(Key);
            else
                defaults.SetBool(false, Key);
            defaults.Synchronize();
        }
    }
}
