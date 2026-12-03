using System.Globalization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace PhotoIt.Data;

public static class PhotoMetadataReader
{
    public static AlbumPhotoMetadata Extract(byte[] imageBytes)
    {
        var metadata = new AlbumPhotoMetadata();

        if (imageBytes.Length == 0)
            return metadata;

        try
        {
            using var stream = new MemoryStream(imageBytes, writable: false);
            var directories = ImageMetadataReader.ReadMetadata(stream);

            var exif = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var gps = directories.OfType<GpsDirectory>().FirstOrDefault();

            if (TryGetDateTime(exif, ExifDirectoryBase.TagDateTimeOriginal, out var dateTaken)
                || TryGetDateTime(exif, ExifDirectoryBase.TagDateTimeDigitized, out dateTaken)
                || TryGetDateTime(exif, ExifDirectoryBase.TagDateTime, out dateTaken)
                || TryGetDateTime(ifd0, ExifDirectoryBase.TagDateTime, out dateTaken))
            {
                if (dateTaken.Kind == DateTimeKind.Unspecified)
                    dateTaken = DateTime.SpecifyKind(dateTaken, DateTimeKind.Local);

                metadata.DateTakenUtc = dateTaken.ToUniversalTime();
            }

            metadata.CameraMake = GetDescription(ifd0, ExifDirectoryBase.TagMake) ?? GetDescription(directories, ExifDirectoryBase.TagMake);
            metadata.CameraModel = GetDescription(ifd0, ExifDirectoryBase.TagModel) ?? GetDescription(directories, ExifDirectoryBase.TagModel);
            metadata.LensModel = GetDescription(directories, ExifDirectoryBase.TagLensModel);
            metadata.FocalLength = GetDescription(directories, ExifDirectoryBase.TagFocalLength);
            metadata.FocalLength35Mm = GetDescription(directories, 41989);
            metadata.SubjectDistance = GetDescription(directories, ExifDirectoryBase.TagSubjectDistance);
            metadata.Flash = GetDescription(directories, ExifDirectoryBase.TagFlash);
            metadata.ExposureTime = GetDescription(directories, ExifDirectoryBase.TagExposureTime);
            metadata.FNumber = GetDescription(directories, ExifDirectoryBase.TagFNumber);
            metadata.IsoSpeed = GetDescription(directories, ExifDirectoryBase.TagIsoEquivalent);
            metadata.ExposureProgram = GetDescription(directories, ExifDirectoryBase.TagExposureProgram);
            metadata.WhiteBalance = GetDescription(directories, ExifDirectoryBase.TagWhiteBalance);

            var width = GetDescription(directories, 40962);
            var height = GetDescription(directories, 40963);
            if (!string.IsNullOrWhiteSpace(width) && !string.IsNullOrWhiteSpace(height))
                metadata.Dimensions = $"{width} x {height}";

            if (gps?.GetGeoLocation() is { } location)
            {
                metadata.Latitude = location.Latitude;
                metadata.Longitude = location.Longitude;
            }

        }
        catch
        {
            // Ignore unreadable metadata; the upload should still succeed.
        }

        return metadata;
    }

    private static string? GetDescription(MetadataExtractor.Directory? directory, int tag)
    {
        if (directory is null || !directory.ContainsTag(tag))
            return null;

        return directory.GetDescription(tag);
    }

    private static string? GetDescription(IEnumerable<MetadataExtractor.Directory> directories, int tag)
    {
        return directories
            .Select(directory => GetDescription(directory, tag))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }

    private static bool TryGetDateTime(MetadataExtractor.Directory? directory, int tag, out DateTime value)
    {
        value = default;

        if (directory is null)
            return false;

        var method = directory.GetType().GetMethod("TryGetDateTime", new[] { typeof(int), typeof(DateTime).MakeByRefType() });
        if (method is not null)
        {
            var parameters = new object?[] { tag, null };
            if ((bool)method.Invoke(directory, parameters)!)
            {
                value = (DateTime)parameters[1]!;
                return true;
            }
        }

        var descriptionMethod = directory.GetType().GetMethod("GetDescription", new[] { typeof(int) });
        var raw = descriptionMethod?.Invoke(directory, new object[] { tag }) as string;
        return DateTime.TryParseExact(
                raw,
                ["yyyy:MM:dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy:MM:dd HH:mm:ssK"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeLocal,
                out value)
            || DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AllowWhiteSpaces, out value);
    }

    private static int? ParsePixelDimension(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var digits = new string(value.SkipWhile(character => !char.IsDigit(character))
            .TakeWhile(char.IsDigit)
            .ToArray());
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result
            : null;
    }
}

public sealed class AlbumPhotoMetadata
{
    public DateTime? DateTakenUtc { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? CameraMake { get; set; }
    public string? CameraModel { get; set; }
    public string? LensModel { get; set; }
    public string? FocalLength { get; set; }
    public string? FocalLength35Mm { get; set; }
    public string? SubjectDistance { get; set; }
    public string? Flash { get; set; }
    public string? Dimensions { get; set; }
    public string? ExposureTime { get; set; }
    public string? FNumber { get; set; }
    public string? IsoSpeed { get; set; }
    public string? ExposureProgram { get; set; }
    public string? WhiteBalance { get; set; }
    public int? PixelWidth { get; set; }
    public int? PixelHeight { get; set; }
}
