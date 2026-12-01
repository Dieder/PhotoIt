using ImageMagick;
using PhotoIt.Data;

namespace PhotoIt.Data.Tests;

public sealed class RawPhotoConverterTests
{
    [Fact]
    public void InstalledMagickRuntimeAdvertisesReadableSonyArwFormat()
    {
        var arwFormat = MagickNET.SupportedFormats
            .SingleOrDefault(format => format.Format == MagickFormat.Arw);

        Assert.NotNull(arwFormat);
        Assert.True(arwFormat.SupportsReading);
    }

    [Fact]
    public void ConvertArwToJpeg_RejectsJpegBytesInsteadOfRelabelingThem()
    {
        var converter = new RawPhotoConverter();
        var jpegHeader = new byte[] { 0xff, 0xd8, 0xff, 0xd9 };

        var exception = Assert.Throws<InvalidDataException>(
            () => converter.ConvertArwToJpeg(jpegHeader));

        Assert.Contains("not a valid Sony ARW", exception.Message);
    }

    [Fact]
    public void ConvertArwToJpeg_ReportsCorruptRawInput()
    {
        var converter = new RawPhotoConverter();
        var corruptTiffHeader = new byte[] { (byte)'I', (byte)'I', 42, 0, 0, 0, 0, 0 };

        var exception = Assert.Throws<InvalidDataException>(
            () => converter.ConvertArwToJpeg(corruptTiffHeader));

        Assert.Contains("corrupt or unsupported", exception.Message);
    }
}
