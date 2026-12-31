using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The pointer and keyboard driven for a paired phone's touchpad and keyboard, the deck's keystroke keys and another
/// computer's keyboard and mouse (the KVM): through XTest on X11 (<see cref="X11Input"/>), and the desktop portal's
/// RemoteDesktop under Wayland (<see cref="PortalRemoteDesktop"/>, the desktop's dialog the first time, then a token kept
/// on this computer). Where the session has neither (a wlroots desktop without the portal) it says it can't, and phones are
/// told this computer can't be driven. Registered by MauiProgram with the way <see cref="LinuxTextInserter.Detect"/> found.
/// </summary>
sealed class LinuxRemoteInput : IRemoteInput, IDisposable
{
    /// <summary>The kernel's left button; the rest follow it (right, middle, back, forward).</summary>
    const int BtnLeft = 0x110;

    readonly X11Input? x11;
    readonly PortalRemoteDesktop? portal;

    public LinuxRemoteInput(LinuxInputBackend backend, uint portalVersion, ILogger<LinuxRemoteInput> logger)
    {
        if (backend == LinuxInputBackend.X11)
            this.x11 = new X11Input();
        else if (backend == LinuxInputBackend.Portal)
            this.portal = new PortalRemoteDesktop(logger, portalVersion);
    }

    public bool IsAvailable => this.x11 != null || this.portal != null;

    /// <summary>X11 asks nothing; under Wayland, once the desktop has allowed it (or will without asking again).</summary>
    public bool IsTrusted => this.portal?.IsAllowed ?? true;

    /// <summary>Wayland: the desktop's own dialog, now.</summary>
    public void RequestTrust() => this.portal?.Ask();

    public string? TrustLocation => null;

    public void Move(double dx, double dy)
    {
        this.x11?.Move(dx, dy);
        this.portal?.Move(dx, dy);
    }

    public void MoveTo(double x, double y)
    {
        this.x11?.MoveTo(x, y);
        this.portal?.MoveTo(x, y);
    }

    public void Button(int which, bool down, int clicks)
    {
        this.x11?.Button(which, down);
        this.portal?.Button(BtnLeft + ButtonIndex(which), down);
    }

    /// <summary>Notcho's button (0 left, 1 right, 2 middle, 3 back, 4 forward) as the kernel's order after BTN_LEFT, which is the same.</summary>
    static int ButtonIndex(int which) => which is >= 0 and <= 4 ? which : 0;

    public void Wheel(double dx, double dy) => this.Scroll(dx, dy, lines: false);

    public void Scroll(double dx, double dy, bool lines)
    {
        this.x11?.Scroll(dx, dy, lines);
        this.portal?.Scroll(dx, dy, lines);
    }

    public void Press(InputKey key, bool down)
    {
        if (!key.OnLinux)
            return;
        this.x11?.Press(key, down);
        this.portal?.Key(key.Linux, down);
    }

    public void Key(InputKey key, IReadOnlyList<string> modifiers)
    {
        var held = modifiers.Select(InputKeys.Modifier).ToList();
        foreach (var modifier in held)
            this.Press(modifier, true);
        this.Press(key, true);
        this.Press(key, false);
        foreach (var modifier in Enumerable.Reverse(held))
            this.Press(modifier, false);
    }

    public void Text(string text)
    {
        if (this.x11 != null)
        {
            X11Typing.Type(text);
            return;
        }
        foreach (var keysym in LinuxKeys.TextKeysyms(text))
            this.portal?.Keysym(keysym);
    }

    public void Dispose() => this.x11?.Dispose();
}
