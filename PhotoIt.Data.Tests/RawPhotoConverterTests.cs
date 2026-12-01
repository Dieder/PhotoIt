using ImageMagick;
using ImageMagick.Drawing;
using PhotoIt.Data;

namespace PhotoIt.Data.Tests;

public sealed class RawPhotoConverterTests
{
    [Theory]
    [InlineData(Orientation.TopLeft, 40, 20, "N", "E", 51.5, 4.25)]
    [InlineData(Orientation.RightTop, 20, 40, "S", "W", -51.5, -4.25)]
    public void EncodeJpegWithSourceExif_RestoresTiffMetadataAndNormalizesOrientation(
        Orientation orientation,
        int expectedWidth,
        int expectedHeight,
        string latitudeRef,
        string longitudeRef,
        double expectedLatitude,
        double expectedLongitude)
    {
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "Synthetic camera");
        exif.SetValue(ExifTag.Model, "Synthetic model");
        exif.SetValue(ExifTag.LensModel, "Synthetic lens");
        exif.SetValue(ExifTag.DateTimeOriginal, "2024:07:08 09:10:11");
        exif.SetValue(ExifTag.GPSLatitudeRef, latitudeRef);
        exif.SetValue(ExifTag.GPSLatitude, new[] { new Rational(51), new Rational(30), new Rational(0) });
        exif.SetValue(ExifTag.GPSLongitudeRef, longitudeRef);
        exif.SetValue(ExifTag.GPSLongitude, new[] { new Rational(4), new Rational(15), new Rational(0) });
        exif.SetValue(ExifTag.Orientation, (ushort)orientation);
        exif.SetValue(ExifTag.XResolution, new Rational(300));
        exif.SetValue(ExifTag.YResolution, new Rational(300));
        exif.SetValue(ExifTag.ResolutionUnit, (ushort)2);
        exif.SetValue(ExifTag.JPEGInterchangeFormat, 100000u);
        exif.SetValue(ExifTag.JPEGInterchangeFormatLength, 1000u);
        var exifBytes = exif.ToByteArray();
        Assert.NotNull(exifBytes);
        var tiff = exifBytes.AsSpan(6).ToArray();
        var sourceMetadata = PhotoMetadataReader.Extract(tiff);
        Assert.Equal("Synthetic camera", sourceMetadata.CameraMake);

        using var decodedPixels = new MagickImage(MagickColors.Red, 40, 20);
        decodedPixels.Draw(new Drawables().FillColor(MagickColors.Blue).Rectangle(20, 0, 39, 19));
        Assert.Null(decodedPixels.GetExifProfile());

        var converted = RawPhotoConverter.EncodeJpegWithSourceExif(decodedPixels, tiff);

        using var jpeg = new MagickImage(converted.Bytes);
        var jpegExif = jpeg.GetExifProfile();
        var jpegMetadata = PhotoMetadataReader.Extract(converted.Bytes);
        Assert.Equal(MagickFormat.Jpeg, jpeg.Format);
        Assert.Equal(expectedWidth, converted.PixelWidth);
        Assert.Equal(expectedHeight, converted.PixelHeight);
        Assert.Equal((uint)expectedWidth, jpeg.Width);
        Assert.Equal((uint)expectedHeight, jpeg.Height);
        Assert.NotNull(jpegExif);
        Assert.Equal((ushort)Orientation.TopLeft, jpegExif.GetValue(ExifTag.Orientation)?.Value);
        using var pixels = jpeg.GetPixels();
        var topRight = pixels.GetPixel(expectedWidth - 1, 0).ToColor();
        Assert.NotNull(topRight);
        Assert.Equal(orientation == Orientation.RightTop, topRight.R > topRight.B);
        Assert.Equal("Synthetic camera", jpegExif.GetValue(ExifTag.Make)?.Value);
        Assert.Equal("Synthetic model", jpegMetadata.CameraModel);
        Assert.Equal("Synthetic lens", jpegMetadata.LensModel);
        Assert.NotNull(sourceMetadata.DateTakenUtc);
        Assert.Equal(sourceMetadata.DateTakenUtc, jpegMetadata.DateTakenUtc);
        Assert.Equal(expectedLatitude, sourceMetadata.Latitude);
        Assert.Equal(expectedLongitude, sourceMetadata.Longitude);
        Assert.Equal(sourceMetadata.Latitude, jpegMetadata.Latitude);
        Assert.Equal(sourceMetadata.Longitude, jpegMetadata.Longitude);
        Assert.Equal(300, jpegExif.GetValue(ExifTag.XResolution)?.Value.ToDouble());
        Assert.Equal(300, jpegExif.GetValue(ExifTag.YResolution)?.Value.ToDouble());
        Assert.Equal((ushort)2, jpegExif.GetValue(ExifTag.ResolutionUnit)?.Value);
        Assert.Null(jpegExif.GetValue(ExifTag.JPEGInterchangeFormat));
        Assert.Null(jpegExif.GetValue(ExifTag.JPEGInterchangeFormatLength));
    }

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
