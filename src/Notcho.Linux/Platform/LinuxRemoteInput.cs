using Shiny;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Not yet: driving the desktop on Wayland goes through the RemoteDesktop portal, a consent dialog and a
/// session of its own, which is work for later. Phones are told this computer can't be driven, and the deck's
/// keystroke keys say so when pressed.
/// </summary>
[Singleton]
sealed class LinuxRemoteInput : IRemoteInput
{
    public bool IsAvailable => false;

    public bool IsTrusted => false;

    public string? TrustLocation => null;

    public void RequestTrust()
    {
    }

    public void Move(double dx, double dy)
    {
    }

    public void Button(int which, bool down, int clicks)
    {
    }

    public void Wheel(double dx, double dy)
    {
    }

    public void Key(InputKey key, IReadOnlyList<string> modifiers)
    {
    }

    public void Text(string text)
    {
    }
}
