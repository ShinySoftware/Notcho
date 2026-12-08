using System.Globalization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using Directory = MetadataExtractor.Directory;

namespace Shiny.ImageConvert.Metadata;

static class MetadataMapper
{
    const string ExifDateFormat = "yyyy:MM:dd HH:mm:ss";


    /// <summary>
    /// Reads every directory MetadataExtractor understands (EXIF, GPS, XMP, IPTC, ICC, PNG text...).
    /// </summary>
    public static ImageMetadata Read(byte[] data)
    {
        using var ms = new MemoryStream(data, false);
        return Read(ms);
    }


    /// <summary>Reads from a seekable stream positioned at the image's start, seeking to the segments it needs.</summary>
    public static ImageMetadata Read(Stream input)
    {
        IReadOnlyList<Directory> directories;
        try
        {
            directories = ImageMetadataReader.ReadMetadata(input);
        }
        catch (ImageProcessingException)
        {
            return new ImageMetadata();
        }

        var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var sub = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var gps = directories.OfType<GpsDirectory>().FirstOrDefault();
        var location = gps?.GetGeoLocation();

        var tags = new Dictionary<string, string>();
        foreach (var dir in directories)
        {
            foreach (var tag in dir.Tags)
            {
                if (tag.Description != null)
                    tags.TryAdd($"{dir.Name}/{tag.Name}", tag.Description);
            }
        }

        DateTime? taken = null;
        if (sub != null && sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var original))
            taken = original;
        else if (ifd0 != null && ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTime, out var dt))
            taken = dt;

        double? altitude = null;
        if (gps != null && gps.TryGetRational(GpsDirectory.TagAltitude, out var alt))
        {
            altitude = alt.ToDouble();
            if (gps.TryGetInt32(GpsDirectory.TagAltitudeRef, out var altRef) && altRef == 1)
                altitude = -altitude;
        }

        return new ImageMetadata
        {
            Description = ifd0?.GetDescription(ExifDirectoryBase.TagImageDescription)?.Trim(),
            Artist = ifd0?.GetString(ExifDirectoryBase.TagArtist)?.Trim(),
            Copyright = ifd0?.GetString(ExifDirectoryBase.TagCopyright)?.Trim(),
            Make = ifd0?.GetString(ExifDirectoryBase.TagMake)?.Trim(),
            Model = ifd0?.GetString(ExifDirectoryBase.TagModel)?.Trim(),
            Software = ifd0?.GetString(ExifDirectoryBase.TagSoftware)?.Trim(),
            DateTaken = taken,
            Orientation = ifd0 != null && ifd0.TryGetInt32(ExifDirectoryBase.TagOrientation, out var o) ? o : null,
            Latitude = location?.Latitude,
            Longitude = location?.Longitude,
            Altitude = altitude,
            LensModel = sub?.GetString(ExifDirectoryBase.TagLensModel)?.Trim(),
            ExposureTime = sub != null && sub.TryGetRational(ExifDirectoryBase.TagExposureTime, out var exp) ? exp.ToDouble() : null,
            FNumber = sub != null && sub.TryGetRational(ExifDirectoryBase.TagFNumber, out var f) ? f.ToDouble() : null,
            Iso = sub != null && sub.TryGetInt32(ExifDirectoryBase.TagIsoEquivalent, out var iso) ? iso : null,
            FocalLength = sub != null && sub.TryGetRational(ExifDirectoryBase.TagFocalLength, out var fl) ? fl.ToDouble() : null,
            Tags = tags
        };
    }


    /// <summary>
    /// Writes the non-null writable fields of <paramref name="metadata"/> into <paramref name="exif"/>.
    /// </summary>
    public static void Apply(ImageMetadata metadata, ExifData exif)
    {
        if (metadata.Description != null)
            SetOrRemove(exif, exif.Ifd0, ExifData.TagImageDescription, metadata.Description);
        if (metadata.Artist != null)
            SetOrRemove(exif, exif.Ifd0, ExifData.TagArtist, metadata.Artist);
        if (metadata.Copyright != null)
            SetOrRemove(exif, exif.Ifd0, ExifData.TagCopyright, metadata.Copyright);
        if (metadata.Make != null)
            SetOrRemove(exif, exif.Ifd0, ExifData.TagMake, metadata.Make);
        if (metadata.Model != null)
            SetOrRemove(exif, exif.Ifd0, ExifData.TagModel, metadata.Model);
        if (metadata.Software != null)
            SetOrRemove(exif, exif.Ifd0, ExifData.TagSoftware, metadata.Software);

        if (metadata.Orientation != null)
        {
            if (metadata.Orientation is < 1 or > 8)
                throw new ArgumentOutOfRangeException(nameof(metadata.Orientation), metadata.Orientation, "EXIF orientation must be 1-8");
            exif.SetShort(exif.Ifd0, ExifData.TagOrientation, (ushort)metadata.Orientation.Value);
        }

        if (metadata.DateTaken != null)
        {
            var value = metadata.DateTaken.Value.ToString(ExifDateFormat, CultureInfo.InvariantCulture);
            exif.SetAscii(exif.Exif, ExifData.TagDateTimeOriginal, value);
            exif.SetAscii(exif.Exif, ExifData.TagDateTimeDigitized, value);
        }

        if (metadata.RemoveLocation)
            exif.Gps.Clear();

        if (metadata.Latitude != null && metadata.Longitude != null)
        {
            if (metadata.Latitude is < -90 or > 90)
                throw new ArgumentOutOfRangeException(nameof(metadata.Latitude), metadata.Latitude, "Latitude must be between -90 and 90");
            if (metadata.Longitude is < -180 or > 180)
                throw new ArgumentOutOfRangeException(nameof(metadata.Longitude), metadata.Longitude, "Longitude must be between -180 and 180");

            exif.SetByte(exif.Gps, ExifData.TagGpsVersion, 2, 3, 0, 0);
            exif.SetAscii(exif.Gps, ExifData.TagGpsLatitudeRef, metadata.Latitude >= 0 ? "N" : "S");
            exif.SetRationals(exif.Gps, ExifData.TagGpsLatitude, ToDms(metadata.Latitude.Value));
            exif.SetAscii(exif.Gps, ExifData.TagGpsLongitudeRef, metadata.Longitude >= 0 ? "E" : "W");
            exif.SetRationals(exif.Gps, ExifData.TagGpsLongitude, ToDms(metadata.Longitude.Value));
        }
        if (metadata.Altitude != null)
        {
            exif.SetByte(exif.Gps, ExifData.TagGpsAltitudeRef, (byte)(metadata.Altitude < 0 ? 1 : 0));
            exif.SetRationals(exif.Gps, ExifData.TagGpsAltitude, ((uint)Math.Round(Math.Abs(metadata.Altitude.Value) * 100), 100));
        }
    }


    /// <summary>
    /// Builds a fresh EXIF block from parsed values - used when the source has no raw EXIF we can copy (e.g. HEIC).
    /// </summary>
    public static ExifData FromMetadata(ImageMetadata metadata)
    {
        var exif = ExifData.Parse(EmptyTiff)!;
        Apply(metadata, exif);
        return exif;
    }


    static readonly byte[] EmptyTiff = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0];


    // an empty string clears the value
    static void SetOrRemove(ExifData exif, List<ExifData.Entry> ifd, ushort tag, string value)
    {
        if (value.Length == 0)
            exif.Remove(ifd, tag);
        else
            exif.SetAscii(ifd, tag, value);
    }


    static (uint, uint)[] ToDms(double value)
    {
        value = Math.Abs(value);
        var degrees = (uint)value;
        var minutesFull = (value - degrees) * 60;
        var minutes = (uint)minutesFull;
        var seconds = (minutesFull - minutes) * 60;
        return [(degrees, 1), (minutes, 1), ((uint)Math.Round(seconds * 10000), 10000)];
    }
}
