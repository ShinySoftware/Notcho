using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>Text through the Windows share UI (Mail, Teams, Nearby Sharing and whatever apps take text), by the notch.</summary>
[Singleton]
sealed class WindowsShareSheet : IShareSheet
{
    /// <summary>Never: the share UI is the system's own window, which takes over at once.</summary>
    public bool IsOpen => false;

    public event EventHandler? OpenChanged
    {
        add { }
        remove { }
    }

    public void ShareText(View anchor, string subject, string text)
        => WindowsShareUi.Show(request =>
        {
            request.Data.Properties.Title = subject;
            request.Data.SetText(text);
            return Task.CompletedTask;
        });
}
