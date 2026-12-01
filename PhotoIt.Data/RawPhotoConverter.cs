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

            var width = checked((int)image.Width);
            var height = checked((int)image.Height);
            var exifProfile = image.GetExifProfile();
            image.Format = MagickFormat.Jpeg;
            image.Quality = 92;
            if (exifProfile is not null)
                image.SetProfile(exifProfile);

            var jpeg = image.ToByteArray();
            if (jpeg.Length < 3 || jpeg[0] != 0xff || jpeg[1] != 0xd8 || jpeg[2] != 0xff)
                throw new InvalidDataException("ImageMagick did not produce a valid JPEG from the ARW file.");

            return new ConvertedRawPhoto(jpeg, width, height);
        }
        catch (MagickException exception)
        {
            throw new InvalidDataException(
                "This ARW file is corrupt or unsupported and could not be converted to JPEG.",
                exception);
        }
    }

    private static bool HasTiffHeader(ReadOnlySpan<byte> source) =>
        source.Length >= 4
        && ((source[0] == (byte)'I' && source[1] == (byte)'I' && source[2] == 42 && source[3] == 0)
            || (source[0] == (byte)'M' && source[1] == (byte)'M' && source[2] == 0 && source[3] == 42));
}
