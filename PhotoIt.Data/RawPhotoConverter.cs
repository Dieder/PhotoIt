using ImageMagick;

namespace PhotoIt.Data;

public sealed record ConvertedRawPhoto(byte[] Bytes, int PixelWidth, int PixelHeight);

public sealed class RawPhotoConverter
{
    public ConvertedRawPhoto ConvertArwToJpeg(byte[] source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length == 0)
            throw new InvalidDataException("The ARW file is empty.");

        var format = MagickNET.SupportedFormats.FirstOrDefault(candidate => candidate.Format == MagickFormat.Arw);
        if (format is null || !format.SupportsReading)
            throw new InvalidOperationException("The configured ImageMagick runtime cannot decode Sony ARW files.");

        if (!HasTiffHeader(source))
            throw new InvalidDataException("The selected file is not a valid Sony ARW image.");

        try
        {
            using var image = new MagickImage(source, MagickFormat.Arw);
            if (image.Width == 0 || image.Height == 0)
                throw new InvalidDataException("The ARW file did not contain a decodable image.");

            return EncodeJpegWithSourceExif(image, source);
        }
        catch (MagickException exception)
        {
            throw new InvalidDataException(
                "This ARW file is corrupt or unsupported and could not be converted to JPEG.",
                exception);
        }
    }

    internal static ConvertedRawPhoto EncodeJpegWithSourceExif(MagickImage image, byte[] source)
    {
        // LibRaw decodes the pixels but does not retain the TIFF/ARW EXIF profile.
        var exifBytes = new byte[checked(source.Length + 6)];
        "Exif\0\0"u8.CopyTo(exifBytes);
        source.CopyTo(exifBytes, 6);
        var exif = new ExifProfile(exifBytes);
        if (exif.Values.Count > 0)
        {
            exif.AllowedIfds = ExifIfds.All;
            exif.RemoveThumbnail();
            // TIFF SubIFDs (330) and pixel/preview offsets refer to storage absent from the JPEG.
            var rawSubIfd = exif.Values.FirstOrDefault(value => (ushort)value.Tag == 330);
            if (rawSubIfd is not null)
                exif.RemoveValue(rawSubIfd.Tag);
            exif.RemoveValue(ExifTag.JPEGInterchangeFormat);
            exif.RemoveValue(ExifTag.JPEGInterchangeFormatLength);
            exif.RemoveValue(ExifTag.StripOffsets);
            exif.RemoveValue(ExifTag.StripByteCounts);
            exif.RemoveValue(ExifTag.TileOffsets);
            exif.RemoveValue(ExifTag.TileByteCounts);
            exif.Rewrite();
            image.SetProfile(exif);
            var orientation = exif.GetValue(ExifTag.Orientation)?.Value;
            if (orientation is >= 1 and <= 8)
                image.Orientation = (Orientation)orientation.Value;

            var xResolution = exif.GetValue(ExifTag.XResolution)?.Value.ToDouble();
            var yResolution = exif.GetValue(ExifTag.YResolution)?.Value.ToDouble();
            var resolutionUnit = exif.GetValue(ExifTag.ResolutionUnit)?.Value;
            if (xResolution is > 0 && yResolution is > 0 && resolutionUnit is 2 or 3)
            {
                image.Density = new Density(
                    xResolution.Value,
                    yResolution.Value,
                    resolutionUnit == 2 ? DensityUnit.PixelsPerInch : DensityUnit.PixelsPerCentimeter);
            }
        }

        image.AutoOrient();
        image.Format = MagickFormat.Jpeg;
        image.Quality = 92;
        var jpeg = image.ToByteArray();
        if (jpeg.Length < 3 || jpeg[0] != 0xff || jpeg[1] != 0xd8 || jpeg[2] != 0xff)
            throw new InvalidDataException("ImageMagick did not produce a valid JPEG from the ARW file.");

        return new ConvertedRawPhoto(jpeg, checked((int)image.Width), checked((int)image.Height));
    }

    private static bool HasTiffHeader(ReadOnlySpan<byte> source) =>
        source.Length >= 4
        && ((source[0] == (byte)'I' && source[1] == (byte)'I' && source[2] == 42 && source[3] == 0)
            || (source[0] == (byte)'M' && source[1] == (byte)'M' && source[2] == 0 && source[3] == 42));
}
