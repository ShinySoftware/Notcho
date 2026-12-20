using AppKit;
using CoreFoundation;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Platforms.MacOS.Handlers;
using Notcho.Views;

namespace Notcho.MacOS;

/// <summary>
/// The AppKit head's Border, with what the notch's surfaces need and the platform's own lacks: a gradient
/// background (it paints solid colours only, and anything else clear), and frosted glass - a blur of
/// whatever is behind the notch window, under the Border's content and cut to its shape - and, from macOS 26, the
/// system's Liquid Glass in its place.
/// </summary>
sealed class NotchSurfaceHandler : BorderHandler
{
    const string GradientName = "NotchoGradient";
    /// <summary>How far past a cut-out shape its glass reaches, which puts the glass's rim out of sight.</summary>
    const double GlassRim = 8;

    NSVisualEffectView? frost;
    CGSize maskSize;
    /// <summary>Holds the Liquid Glass, and passes the pointer through it: see <see cref="UpdateLiquid"/>.</summary>
    NSView? liquid;

    public static MauiAppBuilder Register(MauiAppBuilder builder)
    {
        // After the platform's own: it has already cleared the layer when the background isn't solid.
        Mapper.AppendToMapping("Background", (handler, _) => (handler as NotchSurfaceHandler)?.Paint());
        Mapper.AppendToMapping(Frost.FrostedProperty.PropertyName, (handler, _) => (handler as NotchSurfaceHandler)?.Paint());
        Mapper.AppendToMapping(Frost.LiquidTintProperty.PropertyName, (handler, _) => (handler as NotchSurfaceHandler)?.Paint());
        Mapper.AppendToMapping("Shape", (handler, _) => (handler as NotchSurfaceHandler)?.Reshape());
        // A new content view takes every subview out with the old one, the blur and the glass too.
        Mapper.AppendToMapping("Content", (handler, _) =>
        {
            (handler as NotchSurfaceHandler)?.UpdateFrost();
            (handler as NotchSurfaceHandler)?.UpdateLiquid();
        });
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Border, NotchSurfaceHandler>());
        return builder;
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        this.LetClicksThrough();
        var view = this.PlatformView;
        if (view?.Layer == null)
            return;

        // Without this, a resized layer animates to its new size, behind the notch's own morph.
        CATransaction.Begin();
        CATransaction.DisableActions = true;
        var gradient = view.Layer.Sublayers?.FirstOrDefault(l => l.Name == GradientName);
        if (gradient != null)
            gradient.Frame = view.Layer.Bounds;
        CATransaction.Commit();

        if (this.frost != null)
        {
            this.frost.Frame = view.Bounds;
            this.Mask();
        }
        this.PlaceLiquid();
    }

    /// <summary>
    /// The head makes a Border's tap an NSClickGestureRecognizer, which by AppKit's default holds every mouse-down back
    /// until it knows whether the press is its click, and drops it once it is. A control inside the Border then never
    /// sees the press: the notch's whole surface has a tap (NotchView's Tapped), so a plain Button in a tab (the
    /// Assistant's Send) did nothing when clicked. Nothing in Notcho needs a tap to take a click from a control inside
    /// it, so every Border's recognizers let the press through at once; their own taps still fire. Done on each
    /// arrange, as recognizers are added whenever the Border's gestures change, and setting the flag again costs nothing.
    /// </summary>
    void LetClicksThrough()
    {
        var recognizers = this.PlatformView?.GestureRecognizers;
        if (recognizers == null)
            return;
        foreach (var recognizer in recognizers.Where(r => r.DelaysPrimaryMouseButtonEvents))
            recognizer.DelaysPrimaryMouseButtonEvents = false;
    }

    void Paint()
    {
        var layer = this.PlatformView?.Layer;
        if (layer == null)
            return;

        layer.Sublayers?.FirstOrDefault(l => l.Name == GradientName)?.RemoveFromSuperLayer();
        if (this.VirtualView?.Background is LinearGradientPaint { GradientStops.Length: > 0 } paint)
        {
            layer.BackgroundColor = null;
            var stops = paint.GradientStops.OrderBy(s => s.Offset).ToArray();
            layer.InsertSublayer(new CAGradientLayer
            {
                Name = GradientName,
                Frame = layer.Bounds,
                StartPoint = new CGPoint(paint.StartPoint.X, paint.StartPoint.Y),
                EndPoint = new CGPoint(paint.EndPoint.X, paint.EndPoint.Y),
                Colors = stops.Select(s => ToCGColor(s.Color)).ToArray(),
                Locations = stops.Select(s => new NSNumber(s.Offset)).ToArray()
            }, 0);
        }
        this.UpdateFrost();
        this.UpdateLiquid();
    }

    void Reshape()
    {
        this.maskSize = CGSize.Empty;
        this.Mask();
        this.PlaceLiquid();
    }

    void UpdateFrost()
    {
        var view = this.PlatformView;
        if (view == null)
            return;

        var frosted = this.VirtualView is BindableObject bindable && Frost.GetFrosted(bindable);
        if (!frosted)
        {
            this.frost?.RemoveFromSuperview();
            this.frost = null;
            return;
        }

        // The notch window is never key, so the blur is told to stay on rather than follow the window.
        this.frost ??= new FrostView
        {
            Material = NSVisualEffectMaterial.HudWindow,
            BlendingMode = NSVisualEffectBlendingMode.BehindWindow,
            State = NSVisualEffectState.Active,
            Appearance = NSAppearance.GetAppearance(NSAppearance.NameDarkAqua),
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable
        };
        if (this.frost.Superview != view)
            view.AddSubview(this.frost, NSWindowOrderingMode.Below, null);
        this.frost.Frame = view.Bounds;
        this.maskSize = CGSize.Empty;
        this.Mask();
    }

    /// <summary>
    /// The system's Liquid Glass behind the Border's content, tinted with the fill's colour, while the Border has a
    /// <see cref="Frost.LiquidTintProperty"/> (only on macOS 26 and later: see <see cref="MacPlatformUi.CanLiquidGlass"/>).
    /// It sits in a plain view of its own that passes the pointer on, rather than a subclass of the glass, so nothing of
    /// the glass's class is registered on a macOS that doesn't have it.
    /// </summary>
    void UpdateLiquid()
    {
        var view = this.PlatformView;
        if (view == null)
            return;

        var tint = this.VirtualView is BindableObject bindable ? Frost.GetLiquidTint(bindable) : null;
        if (tint == null || !OperatingSystem.IsMacOSVersionAtLeast(26))
        {
            this.liquid?.RemoveFromSuperview();
            this.liquid = null;
            return;
        }

        if (this.liquid == null)
        {
            this.liquid = new PassThroughView { WantsLayer = true };
            this.liquid.AddSubview(new NSGlassEffectView { Style = NSGlassEffectViewStyle.Regular });
        }
        if (this.liquid.Subviews.FirstOrDefault() is NSGlassEffectView glass)
        {
            // Black is no tint at all: the plain glass, darkened just enough for the notch's white text.
            glass.TintColor = tint == Colors.Black
                ? NSColor.FromRgba(0, 0, 0, 0.22f)
                : NSColor.FromRgba(tint.Red, tint.Green, tint.Blue, 0.45f);
            glass.Appearance = NSAppearance.GetAppearance(NSAppearance.NameDarkAqua);
        }
        if (this.liquid.Superview != view)
            view.AddSubview(this.liquid, NSWindowOrderingMode.Below, null);
        this.PlaceLiquid();
    }

    /// <summary>
    /// The glass over the Border, its corners the shape's bottom ones. The glass rounds every corner alike, so it reaches
    /// above the Border by a corner's height, cut off by its holder: the top stays square, where the notch meets the
    /// screen's edge. Where one bottom corner is squarer than the other (the notch, with a popout joined to one end of it),
    /// it reaches past that side too, and its outline cuts that corner. A shape that isn't a rectangle (the curves beside a
    /// join) is cut out of a larger piece, so the glass's bright rim isn't drawn down the edges that join.
    /// </summary>
    void PlaceLiquid()
    {
        var view = this.PlatformView;
        if (this.liquid == null || view == null || !OperatingSystem.IsMacOSVersionAtLeast(26))
            return;

        var bounds = view.Bounds;
        var corners = (this.VirtualView?.Shape as RoundRectangle)?.CornerRadius;
        var radius = corners is { } c ? Math.Max(c.BottomLeft, c.BottomRight) : 0;
        var beyond = corners == null ? GlassRim : 0;
        var left = corners is { } l && l.BottomLeft < radius ? radius : beyond;
        var right = corners is { } r && r.BottomRight < radius ? radius : beyond;
        CATransaction.Begin();
        CATransaction.DisableActions = true;
        this.liquid.Frame = bounds;
        this.liquid.Layer!.MasksToBounds = true;
        if (this.liquid.Subviews.FirstOrDefault() is NSGlassEffectView glass)
        {
            glass.CornerRadius = (nfloat)radius;
            // The holder is flipped, so above it is a negative y.
            glass.Frame = new CGRect(-left, -radius - beyond, bounds.Width + left + right, bounds.Height + radius + beyond * 2);
        }
        // Cut to the Border's own outline as well: the open panel's pieces have top corners of their own (the card) or
        // aren't rectangles at all (the curves either side of the neck), which the glass's one radius can't make.
        var outline = bounds.Width > 0 && bounds.Height > 0 ? this.Outline(bounds.Size) : null;
        this.liquid.Layer.Mask = outline == null ? null : new CAShapeLayer { Path = outline, Frame = new CGRect(0, 0, bounds.Width, bounds.Height) };
        CATransaction.Commit();
    }

    /// <summary>
    /// Cuts the blur to the Border's shape. A blur of what's behind the window is drawn by the window server,
    /// which goes by the effect view's mask image rather than the layer mask the Border clips its content with.
    /// </summary>
    void Mask()
    {
        var view = this.PlatformView;
        var size = view?.Bounds.Size ?? CGSize.Empty;
        if (this.frost == null || size.Width <= 0 || size.Height <= 0 || size == this.maskSize)
            return;

        this.maskSize = size;
        var outline = this.Outline(size);
        if (outline == null)
        {
            // No shape: the whole rectangle. The binding says non-null, but AppKit takes nil for no mask.
            this.frost.MaskImage = null!;
            return;
        }

        // Flipped, so the outline's top-left origin lands where the Border's (also flipped) has it.
        this.frost.MaskImage = NSImage.ImageWithSize(size, true, _ =>
        {
            var context = NSGraphicsContext.CurrentContext?.CGContext;
            if (context == null)
                return false;
            context.AddPath(outline);
            context.SetFillColor(new CGColor(0, 0, 0, 1));
            context.FillPath();
            return true;
        });
    }

    /// <summary>
    /// The Border's outline at <paramref name="size"/>, in its own (flipped) coordinates, or null for none. A rounded
    /// rectangle is drawn with true arcs, each corner its own radius: flattened into straight lines, its corners came out
    /// as visible diagonal cuts across the glass (a slant at the open panel's bottom corner). Any other shape (the curves
    /// beside the neck, a few points across) is flattened.
    /// </summary>
    CGPath? Outline(CGSize size)
    {
        var shape = this.VirtualView?.Shape;
        if (shape is RoundRectangle round)
            return Rounded(size.Width, size.Height, round.CornerRadius);
        var flat = shape?.PathForBounds(new Rect(0, 0, size.Width, size.Height))?.GetFlattenedPath();
        return flat == null ? null : ToCGPath(flat);
    }

    /// <summary>A rectangle with each corner rounded by its own radius, clockwise from the top-left, y downwards.</summary>
    static CGPath Rounded(nfloat width, nfloat height, CornerRadius radii)
    {
        nfloat Fit(double r) => (nfloat)Math.Clamp(r, 0, Math.Min(width, height) / 2);
        var (tl, tr, br, bl) = (Fit(radii.TopLeft), Fit(radii.TopRight), Fit(radii.BottomRight), Fit(radii.BottomLeft));
        var path = new CGPath();
        path.MoveToPoint(tl, 0);
        path.AddLineToPoint(width - tr, 0);
        path.AddArcToPoint(width, 0, width, tr, tr);
        path.AddLineToPoint(width, height - br);
        path.AddArcToPoint(width, height, width - br, height, br);
        path.AddLineToPoint(bl, height);
        path.AddArcToPoint(0, height, 0, height - bl, bl);
        path.AddLineToPoint(0, tl);
        path.AddArcToPoint(0, 0, tl, 0, tl);
        path.CloseSubpath();
        return path;
    }

    /// <summary>A flattened path: moves, lines and closes only.</summary>
    static CGPath ToCGPath(PathF flat)
    {
        var path = new CGPath();
        var point = 0;
        foreach (var operation in flat.SegmentTypes)
        {
            if (operation == PathOperation.Close)
                path.CloseSubpath();
            else if (point < flat.Count)
            {
                var p = flat[point++];
                if (operation == PathOperation.Move)
                    path.MoveToPoint(p.X, p.Y);
                else
                    path.AddLineToPoint(p.X, p.Y);
            }
        }
        return path;
    }

    static CGColor ToCGColor(Color c) => new(c.Red, c.Green, c.Blue, c.Alpha);

    /// <summary>Only a backdrop: the pointer goes to the content over it, or to the Border it sits in.</summary>
    sealed class FrostView : NSVisualEffectView
    {
        public override NSView? HitTest(CGPoint point) => null;
    }

    /// <summary>
    /// The Liquid Glass's holder: a backdrop too, flipped like the Border so its top is y = 0. The window it's put in is
    /// kept looking inactive (<see cref="MacInactiveLook"/>), so the glass looks the same whichever app is in front.
    /// </summary>
    sealed class PassThroughView : NSView
    {
        public override bool IsFlipped => true;

        public override NSView? HitTest(CGPoint point) => null;

        public override void ViewDidMoveToWindow()
        {
            base.ViewDidMoveToWindow();
            if (this.Window is { } window)
                MacInactiveLook.Keep(window);
        }
    }
}
