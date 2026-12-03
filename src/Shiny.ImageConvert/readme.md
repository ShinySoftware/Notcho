# Shiny.ImageConvert

Convert images between JPEG, PNG, WebP, BMP, ICO and HEIC, resize them, set compression quality, and read/write EXIF metadata. Runs on .NET 10 (Windows/macOS/Linux), iOS, Mac Catalyst, macOS and Android.

```csharp
services.AddImageConvert();

// IImageConverter converter
await converter.ConvertFileAsync("photo.heic", "photo.jpg", new ImageConvertOptions
{
    Width = 1600,                                  // fit inside 1600x1200, aspect kept
    Height = 1200,
    Quality = 80,
    Metadata = MetadataMode.PreserveExceptLocation // keep camera/date, drop GPS
});

var exif = await converter.GetMetadataAsync(stream);   // camera, date taken, GPS, every tag
await converter.WriteMetadataAsync(input, output, new ImageMetadata { Copyright = "(c) Me" }); // pixels untouched
```

| Format | Read | Write |
|---|---|---|
| JPEG, PNG, WebP, BMP, ICO | all | all |
| GIF | all (first frame) | - |
| HEIC | iOS/macOS, Android 9+ | iOS/macOS |
| AVIF | iOS 16+/macOS 13+, Android 12+ | - |

EXIF writing is supported for JPEG, PNG and WebP everywhere, and HEIC on Apple. JPEG / PNG / WebP metadata is
rewritten in place without touching the pixels; HEIC is re-encoded at full quality, because ImageIO's lossless copy can
only merge XMP and silently drops changes to existing EXIF tags.

`StripMetadataAsync` also removes XMP, IPTC and comments from JPEG / PNG / WebP, and keeps the EXIF orientation
(the pixels aren't rotated, so without it the picture would show on its side) and the colour profile.
