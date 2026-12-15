using CoreGraphics;
using Foundation;
using ImageIO;
using SkiaSharp;
using Shiny.ImageConvert.Internals;

namespace Shiny.ImageConvert;

public partial class ImageConverter
{
    private static partial IPlatformImageCodec? CreatePlatformCodec() => new AppleImageCodec();
}


/// <summary>
/// ImageIO: HEIC/AVIF decode and HEIC encode.
/// </summary>
sealed class AppleImageCodec : IPlatformImageCodec
{
    const string HeicUti = "public.heic";
    const string AvifUti = "public.avif";

    readonly HashSet<string> readable = new(CGImageSource.TypeIdentifiers?.OfType<string>() ?? []);
    readonly HashSet<string> writable = new(CGImageDestination.TypeIdentifiers?.OfType<string>() ?? []);


    public bool CanDecode(ImageFormat format) => format switch
    {
        ImageFormat.Heic => this.readable.Contains(HeicUti),
        ImageFormat.Avif => this.readable.Contains(AvifUti),
        _ => false
    };


    public bool CanEncode(ImageFormat format) => format switch
    {
        ImageFormat.Heic => this.writable.Contains(HeicUti),
        _ => false
    };


    public SKBitmap? Decode(byte[] data, ImageFormat format)
    {
        using var nsData = NSData.FromArray(data);
        using var source = CGImageSource.FromData(nsData);
        if (source == null || source.ImageCount == 0)
            return null;

        var props = source.GetProperties(0);
        var w = props?.PixelWidth ?? 0;
        var h = props?.PixelHeight ?? 0;

        // a full-size "thumbnail" with the transform applied gives an upright image
        using var image = source.CreateThumbnail(0, new CGImageThumbnailOptions
        {
            CreateThumbnailFromImageAlways = true,
            CreateThumbnailWithTransform = true,
            MaxPixelSize = Math.Max(w, h) > 0 ? Math.Max(w, h) : null
        });
        if (image == null)
            return null;

        var info = new SKImageInfo((int)image.Width, (int)image.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        using var colorSpace = CGColorSpace.CreateSrgb();
        using var context = new CGBitmapContext(
            bitmap.GetPixels(),
            info.Width,
            info.Height,
            8,
            bitmap.RowBytes,
            colorSpace,
            CGBitmapFlags.PremultipliedLast | CGBitmapFlags.ByteOrder32Big
        );
        context.DrawImage(new CGRect(0, 0, info.Width, info.Height), image);
        return bitmap;
    }


    public (int Width, int Height, bool HasAlpha)? Measure(Stream input, ImageFormat format)
    {
        // A file on disk is opened by ImageIO itself, which reads the properties from the header; anything else is
        // decoded the long way.
        var file = (input as FileStream)?.Name;
        if (file == null || !this.CanDecode(format))
            return null;

        using var url = NSUrl.FromFilename(file);
        using var source = CGImageSource.FromUrl(url);
        if (source == null || source.ImageCount == 0)
            return null;

        var props = source.GetProperties(0);
        var w = props?.PixelWidth ?? 0;
        var h = props?.PixelHeight ?? 0;
        if (w <= 0 || h <= 0)
            return null;

        // EXIF orientations 5 to 8 turn it on its side.
        var orientation = (int?)props!.Orientation ?? 1;
        // kCGImagePropertyHasAlpha: not typed on the properties.
        using var alphaKey = new NSString("HasAlpha");
        var alpha = props.Dictionary.TryGetValue(alphaKey, out var value) && value is NSNumber { BoolValue: true };
        return orientation >= 5 ? (h, w, alpha) : (w, h, alpha);
    }


    public void Encode(SKBitmap bitmap, ImageFormat format, int quality, PlatformMetadata? metadata, Stream output)
    {
        using var rgba = bitmap.ColorType == SKColorType.Rgba8888 ? null : bitmap.Copy(SKColorType.Rgba8888);
        var src = rgba ?? bitmap;
        var alpha = src.AlphaType == SKAlphaType.Opaque
            ? CGBitmapFlags.NoneSkipLast
            : CGBitmapFlags.PremultipliedLast;

        using var colorSpace = CGColorSpace.CreateSrgb();
        using var context = new CGBitmapContext(
            src.GetPixels(),
            src.Width,
            src.Height,
            8,
            src.RowBytes,
            colorSpace,
            alpha | CGBitmapFlags.ByteOrder32Big
        );
        using var image = context.ToImage()
            ?? throw new InvalidOperationException("Failed to create CGImage");

        using var data = new NSMutableData();
        using var dest = CGImageDestination.Create(data, HeicUti, 1)
            ?? throw new NotSupportedException("HEIC encoding is not available on this device");

        var properties = BuildProperties(metadata);
        properties[new NSString("kCGImageDestinationLossyCompressionQuality")] = NSNumber.FromFloat(quality / 100f);
        dest.AddImage(image, properties);
        if (!dest.Close())
            throw new InvalidOperationException("Failed to encode HEIC image");

        using var stream = data.AsStream();
        stream.CopyTo(output);
    }


    public bool CanWriteMetadata(ImageFormat format) => format switch
    {
        ImageFormat.Heic => this.writable.Contains(HeicUti) && this.readable.Contains(HeicUti),
        ImageFormat.Avif => this.writable.Contains(AvifUti) && this.readable.Contains(AvifUti),
        _ => false
    };


    public void WriteMetadata(byte[] data, ImageFormat format, ImageMetadata? metadata, Stream output)
    {
        using var nsData = NSData.FromArray(data);
        using var source = CGImageSource.FromData(nsData)
            ?? throw new InvalidOperationException("Failed to read image");

        using var result = new NSMutableData();
        using var dest = CGImageDestination.Create(result, format == ImageFormat.Avif ? AvifUti : HeicUti, 1)
            ?? throw new NotSupportedException($"Writing {format} is not available on this device");

        if (metadata == null)
        {
            // strip: CGImageDestinationCopyImageSource rewrites the container without recompressing
            var strip = new CGCopyImageSourceOptions
            {
                Metadata = new CGMutableImageMetadata(),
                NullableMergeMetadata = false,
                NullableShouldExcludeGps = true,
                NullableShouldExcludeXmp = true
            };
            if (!dest.CopyImageSource(source, strip, out var error))
                throw new InvalidOperationException($"Failed to write {format} metadata: {error?.LocalizedDescription}");
        }
        else
        {
            // CopyImageSource can only merge XMP: a new tag lands in XMP alone and a changed EXIF tag (Make, Model...)
            // is silently dropped. AddImageFromSource writes real EXIF / TIFF / GPS, merged per key with the source's,
            // at the cost of a re-encode - done at full quality. NSNull removes a key.
            var properties = new NSMutableDictionary
            {
                [new NSString("kCGImageDestinationLossyCompressionQuality")] = NSNumber.FromFloat(1f)
            };
            Apply(metadata, (dict, key, value) =>
            {
                var v = value ?? NSNull.Null;
                if (dict == "")
                {
                    properties[key] = v;
                    return;
                }
                if (properties[dict] is not NSMutableDictionary sub)
                {
                    sub = new NSMutableDictionary();
                    properties[dict] = sub;
                }
                sub[key] = v;
            });
            if (metadata.RemoveLocation && !metadata.HasLocation)
                properties["{GPS}"] = NSNull.Null;

            dest.AddImage(source, 0, properties);
            if (!dest.Close())
                throw new InvalidOperationException($"Failed to write {format} metadata");
        }

        using var stream = result.AsStream();
        stream.CopyTo(output);
    }


    static NSMutableDictionary BuildProperties(PlatformMetadata? metadata)
    {
        var properties = new NSMutableDictionary();
        if (metadata == null)
            return properties;

        if (metadata.Source != null)
        {
            using var nsData = NSData.FromArray(metadata.Source);
            using var source = CGImageSource.FromData(nsData);
            var existing = source?.CopyProperties((NSDictionary?)null, 0);
            if (existing != null)
            {
                foreach (var key in new[] { "{TIFF}", "{Exif}", "{GPS}", "{IPTC}" })
                {
                    if (existing[key] is NSDictionary sub)
                        properties[key] = new NSMutableDictionary(sub);
                }
            }
        }

        if (metadata.RemoveLocation)
            properties.Remove(new NSString("{GPS}"));

        if (metadata.ResetOrientation)
        {
            properties["Orientation"] = NSNumber.FromInt32(1);
            if (properties["{TIFF}"] is NSMutableDictionary tiff)
                tiff["Orientation"] = NSNumber.FromInt32(1);
        }

        if (metadata.Overrides != null)
        {
            Apply(metadata.Overrides, (dict, key, value) =>
            {
                if (dict == "")
                {
                    if (value == null)
                        properties.Remove(new NSString(key));
                    else
                        properties[key] = value;
                    return;
                }
                if (properties[dict] is not NSMutableDictionary sub)
                {
                    sub = new NSMutableDictionary();
                    properties[dict] = sub;
                }
                if (value == null)
                    sub.Remove(new NSString(key));
                else
                    sub[key] = value;
            });
        }
        return properties;
    }


    /// <summary>
    /// Maps the writable fields to ImageIO property dictionaries. A null value means remove.
    /// </summary>
    static void Apply(ImageMetadata m, Action<string, string, NSObject?> set)
    {
        void Text(string dict, string key, string? value)
        {
            if (value != null)
                set(dict, key, value.Length == 0 ? null : new NSString(value));
        }

        Text("{TIFF}", "ImageDescription", m.Description);
        Text("{TIFF}", "Artist", m.Artist);
        Text("{TIFF}", "Copyright", m.Copyright);
        Text("{TIFF}", "Make", m.Make);
        Text("{TIFF}", "Model", m.Model);
        Text("{TIFF}", "Software", m.Software);

        if (m.Orientation != null)
        {
            set("", "Orientation", NSNumber.FromInt32(m.Orientation.Value));
            set("{TIFF}", "Orientation", NSNumber.FromInt32(m.Orientation.Value));
        }

        if (m.DateTaken != null)
        {
            var value = m.DateTaken.Value.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            Text("{Exif}", "DateTimeOriginal", value);
            Text("{Exif}", "DateTimeDigitized", value);
        }

        if (m.Latitude != null && m.Longitude != null)
        {
            set("{GPS}", "Latitude", NSNumber.FromDouble(Math.Abs(m.Latitude.Value)));
            Text("{GPS}", "LatitudeRef", m.Latitude >= 0 ? "N" : "S");
            set("{GPS}", "Longitude", NSNumber.FromDouble(Math.Abs(m.Longitude.Value)));
            Text("{GPS}", "LongitudeRef", m.Longitude >= 0 ? "E" : "W");
        }
        if (m.Altitude != null)
        {
            set("{GPS}", "Altitude", NSNumber.FromDouble(Math.Abs(m.Altitude.Value)));
            set("{GPS}", "AltitudeRef", NSNumber.FromInt32(m.Altitude < 0 ? 1 : 0));
        }
    }
}
