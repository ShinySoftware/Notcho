using AppKit;
using Foundation;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The share menu (<see cref="NSSharingServicePicker"/>): Messages, Mail, AirDrop, Notes and whatever else is set up,
/// shown under the button that asked for it.
/// </summary>
[Singleton]
sealed class MacShareSheet : IShareSheet
{
    // Kept while its menu shows: the picker and its delegate are otherwise let go of before anything is chosen.
    NSSharingServicePicker? picker;
    Chooser? chooser;

    public bool IsOpen => this.picker != null;

    public event EventHandler? OpenChanged;

    public void ShareText(View anchor, string subject, string text)
    {
        if (anchor.Handler?.PlatformView is not NSView view || view.Window == null)
            return;

        var picker = new NSSharingServicePicker([new NSString(text)]);
        var chooser = new Chooser(subject, this.Chosen);
        picker.Delegate = chooser;
        this.picker = picker;
        this.chooser = chooser;
        this.OpenChanged?.Invoke(this, EventArgs.Empty);
        picker.ShowRelativeToRect(view.Bounds, view, NSRectEdge.MinYEdge);
    }

    /// <summary>
    /// Something was picked, or the menu was put away (<paramref name="service"/> null). What was picked opens a window
    /// of its own (Messages' and Mail's compose), so Notcho comes forward for it to take the keyboard.
    /// </summary>
    void Chosen(NSSharingService? service)
    {
        if (service != null)
            NSApplication.SharedApplication.Activate();
        this.picker = null;
        this.chooser = null;
        this.OpenChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gives a chosen service the subject (Mail's), and says when the menu is done with.</summary>
    sealed class Chooser(string subject, Action<NSSharingService?> chosen) : NSSharingServicePickerDelegate
    {
        public override void DidChooseSharingService(NSSharingServicePicker sharingServicePicker, NSSharingService? service)
        {
            if (service != null)
                service.Subject = subject;
            chosen(service);
        }
    }
}
