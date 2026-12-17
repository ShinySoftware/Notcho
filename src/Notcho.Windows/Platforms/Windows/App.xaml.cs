namespace Notcho.WinUI;

/// <summary>The WinUI entry point. Everything the app is lives in the MAUI app it creates.</summary>
public partial class App : MauiWinUIApplication
{
    public App()
    {
        // Started elevated only to install the virtual display driver: done here, and the process exits before any of
        // the app is made.
        Notcho.Windows.WindowsVirtualDisplayDriver.RunIfAsked();
        this.InitializeComponent();
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
