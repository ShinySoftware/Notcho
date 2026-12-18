using System.Runtime.InteropServices;
using AVFoundation;
using Foundation;
using ScreenCaptureKit;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Meeting recordings with ScreenCaptureKit: what the Mac plays and the microphone, both from one <see cref="SCStream"/>
/// on one clock, written as two AAC tracks of one QuickTime file (<see cref="MacMeetingRecording"/>), which Episode's
/// transcriber mixes down to one for Whisper. Nothing of the screen is kept: the stream's picture is the smallest it can
/// be and thrown away.
/// </summary>
/// <remarks>
/// The microphone through ScreenCaptureKit needs macOS 15; on 14 there's no Meeting minutes (<see cref="IsSupported"/>),
/// rather than a recording of only one side. What the Mac plays needs Screen Recording, the same permission Capture asks
/// for (and remembers asking for, by the same key); the microphone needs its own.
/// </remarks>
[Singleton]
sealed class MacMeetingRecorder : IMeetingRecorder
{
    const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    /// <summary>Capture's key, set once the system's prompt has been shown, so a refusal reads as one rather than "not asked yet".</summary>
    const string AskedKey = "CapturePermissionAsked";

    [DllImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CGPreflightScreenCaptureAccess();

    [DllImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CGRequestScreenCaptureAccess();

    readonly MacMeetingRecorderLocalized l;

    public MacMeetingRecorder(Notcho.MacOS.MacMeetingRecorderLocalized l) => this.l = l;

    public bool IsSupported => OperatingSystem.IsMacOSVersionAtLeast(15);

    public string? Unsupported => this.IsSupported ? null : this.l.NeedsMacOS15;

    public string Extension => ".mov";

    public IReadOnlyList<MeetingMicrophone> Microphones
    {
        get
        {
            using var session = AVCaptureDeviceDiscoverySession.Create(
                [AVCaptureDeviceType.Microphone, AVCaptureDeviceType.External],
                AVMediaTypes.Audio,
                AVCaptureDevicePosition.Unspecified);
            var found = session.Devices.Select(d => new MeetingMicrophone(d.UniqueID, d.LocalizedName)).ToList();
            var fallback = AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Audio)?.UniqueID;
            return found.OrderByDescending(m => m.Id == fallback).ToList();
        }
    }

    public bool CanHearComputer => CGPreflightScreenCaptureAccess();

    public bool ComputerDenied => !CGPreflightScreenCaptureAccess() && NSUserDefaults.StandardUserDefaults.BoolForKey(AskedKey);

    public Task RequestComputerAsync()
    {
        if (!CGPreflightScreenCaptureAccess())
        {
            NSUserDefaults.StandardUserDefaults.SetBool(true, AskedKey);
            CGRequestScreenCaptureAccess();
        }
        return Task.CompletedTask;
    }

    public bool CanHearMicrophone => AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Audio) == AVAuthorizationStatus.Authorized;

    public bool MicrophoneDenied => AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Audio) is AVAuthorizationStatus.Denied or AVAuthorizationStatus.Restricted;

    public Task RequestMicrophoneAsync() => AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Audio);

    public async Task<IMeetingRecording> StartAsync(MeetingRecorderSettings settings, string path, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(15))
            throw new InvalidOperationException(this.l.NeedsMacOS15);
        // Asked the first time Record is pressed; once refused, only System Settings can change it.
        if (AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Audio) == AVAuthorizationStatus.NotDetermined)
            await this.RequestMicrophoneAsync();
        if (!this.CanHearMicrophone)
            throw new InvalidOperationException(this.l.NoMicrophone);
        // Never one side of a call quietly: without Screen Recording it doesn't record, and says how to have both.
        if (settings.ComputerSound && !this.CanHearComputer)
        {
            await this.RequestComputerAsync();
            throw new InvalidOperationException(this.l.NoComputer);
        }
        var computer = settings.ComputerSound;

        // A stream needs something on screen to capture, even for sound alone: the main display, its picture thrown away.
        using var content = await SCShareableContent.GetShareableContentAsync(false, true);
        cancellationToken.ThrowIfCancellationRequested();
        var display = content.Displays.FirstOrDefault() ?? throw new InvalidOperationException(this.l.NoDisplay);
        using var filter = new SCContentFilter(display, [], [], SCContentFilterOption.Exclude);
        return await MacMeetingRecording.StartAsync(filter, computer, settings.MicrophoneId, path, this.l);
    }
}
