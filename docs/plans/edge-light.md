# Plan: Edge Light

A soft white glow round the edges of the screen that lights a face on a video call or a talk on camera, the way a ring
light does, lit only by presentation mode. Part of Presentation: a step presentation mode can include, and on Windows and
Linux a section of its own on the Presentation tab and brightness keys and a dial.

Linux has it on X11 only: Wayland lets no app put a click-through window over the others, so there the light isn't
offered. Out of scope: a global hotkey, a hole round the pointer (WindowsEdgeLight's hover reveal).

## What we know today

- **macOS 26.2 has an Edge Light of its own**, in Control Center's Video Effects, lit while an app uses the camera.
  AVFoundation has `AVCaptureDevice.isEdgeLightEnabled` / `isEdgeLightActive` (read only),
  `AVCaptureDeviceFormat.isEdgeLightSupported`, and `showSystemUserInterface(.videoEffects)` to open the menu (it does
  nothing from an app that isn't using the camera). Nothing turns it on: Control Center draws it through
  `RingLightHelper.xpc`, behind the private entitlement `com.apple.private.controlcenter.ringlighthelper`, and there's no
  Shortcuts action. So Notcho draws its own on a Mac too, and gives way to the Mac's.
- **The heads already draw overlays this way.** The Mac's Dictation pill is a non-activating `NSPanel` at the screen
  saver's level on every Space.
- **Capture exclusion is reliable only on Windows.** `NSWindowSharingType.None` is asked for on a Mac, but recent macOS
  lets ScreenCaptureKit capture such windows anyway, so Settings promises it only "where the system allows".
- **Scott Hanselman's WindowsEdgeLight** (WPF) is the model: a transparent, topmost window per monitor, click-through
  (`WS_EX_TRANSPARENT | WS_EX_LAYERED`), left out of captures (`WDA_EXCLUDEFROMCAPTURE`), an 80 DIP frame drawn as a
  rounded band with a blur, brightness 20-100%, and colour temperature lerped from a cool (220, 235, 255) to a warm
  (255, 220, 180) white.
- **Windows' capture overlay draws this way already**: a layered Win32 window drawn with SkiaSharp into a DIB, on a
  thread of its own.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Where it lives | The Presentation chip: `EdgeLightService`, a presentation step, keys and a dial | It's for being on camera, which is what presentation mode gets a computer ready for. |
| Platform seam | `IEdgeLight { Show(EdgeLightLook), Hide() }` for the light Notcho draws (macOS, Windows, Linux X11); `ISystemEdgeLight { IsSupported, IsEnabled, IsActive, ShowControls() }` for the Mac's own | The chip checks `IsAvailable` and hides everything when there's none (Wayland). |
| The Mac's own | Ours steps aside while the Mac's is showing (`IsActive`, looked at every second while ours is wanted) and comes back when it stops. The Presentation tab and the Mirror tab have a button to its Video Effects menu; Mirror's shows whether it's switched on | Two glows would be one too many, and only Control Center can switch the Mac's: the menu only opens from an app using the camera, which Mirror is. |
| Drawing on a Mac | One borderless window per display, a `CAShapeLayer` band (even-odd: the screen minus a rounded rect) whose shadow in the same colour is the glow | No drawing by hand; a look change is a few layer properties. |
| The look | Brightness 10-100%, warmth 0-1 (cool to warm white), width 40-160 pt, main display or every display | WindowsEdgeLight's controls, plus the width it fixes at 80. |
| Drawing on Windows | One layered window per monitor, the band drawn by Skia with a blur mask filter, on its own STA thread woken through a message-only window | The capture overlay's pattern; `WM_DISPLAYCHANGE` lays the windows out again. |
| Drawing on Linux | X11 only: registered when the session isn't Wayland. One undecorated GTK window per monitor, full screen on it, an empty input region (click-through), a user time of 0 (no focus when mapped), and `_NET_WM_STATE_ABOVE`, `_STICKY`, `_SKIP_TASKBAR`, `_SKIP_PAGER` asked for on each map. The band drawn by Skia as on Windows, into a `GdkMemoryTexture` in a `GtkPicture` | Plain GTK windows, not MAUI ones: there's only a picture in them. A look change redraws the texture in place; a monitor added, removed or resized lays the windows out again. On Wayland nothing keeps an app's window above the others, so the chip hides the light. |
| The band's outer edge | Drawn past the display's edge | Only the inner edge goes soft; the light reaches the bezel. |
| Who turns it on | Presentation mode alone: on when it starts, off when it stops; nothing written down | A light for being on camera, which is what presentation mode is for. Notcho's dies with Notcho, so there's nothing to put right after a crash. |
| Keys | `edgelight.brighter`, `edgelight.dimmer` (15% steps), dial `dial.edgelight` (5% steps, no press), Windows and Linux; none turns it on. `edgelight.toggle` is gone, and a key saved with it shows as missing | Ids are saved in layouts: never renamed. |
