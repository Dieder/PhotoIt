using PhotoIt.Data;

namespace PhotoIt.Data.Tests;

public sealed class PhotoUploadRulesTests
{
    [Theory]
    [InlineData("photo.jpg", "image/jpeg", ".jpg")]
    [InlineData("photo.RW2", "application/octet-stream", ".rw2")]
    [InlineData("photo.ARW", "application/octet-stream", ".arw")]
    [InlineData("photo.arw", "application/x-sony-arw", ".arw")]
    [InlineData("video.mp4", "video/mp4", ".mp4")]
    public void ValidateFile_AcceptsSupportedFormats(string fileName, string contentType, string expectedExtension)
    {
        var extension = PhotoUploadRules.ValidateFile(fileName, contentType, 1024);

        Assert.Equal(expectedExtension, extension);
        Assert.NotEmpty(PhotoUploadRules.GetContentType(extension));
    }

    [Theory]
    [InlineData("DSC0001.ARW", "DSC0001.jpg")]
    [InlineData("DSC0001.arw", "DSC0001.jpg")]
    [InlineData("DSC0001.JPG", "DSC0001.JPG")]
    public void GetStoredFileName_UsesJpegNameOnlyForRawFiles(string fileName, string expected)
    {
        Assert.Equal(expected, PhotoUploadRules.GetStoredFileName(fileName));
    }

    [Fact]
    public void GetStoredFileExtension_UsesJpegForArwAndPreservesJpeg()
    {
        Assert.Equal(".jpg", PhotoUploadRules.GetStoredFileExtension(".ARW"));
        Assert.Equal(".jpeg", PhotoUploadRules.GetStoredFileExtension(".JPEG"));
        Assert.Equal("image/jpeg", PhotoUploadRules.GetContentType(".jpg"));
        Assert.Equal("application/octet-stream", PhotoUploadRules.GetContentType(".arw"));
    }

    [Fact]
    public void ValidateFile_RejectsUnrelatedApplicationContentTypeForArw()
    {
        Assert.Throws<InvalidOperationException>(
            () => PhotoUploadRules.ValidateFile("photo.arw", "application/pdf", 1024));
    }

    [Theory]
    [InlineData("document.pdf", "application/pdf", 1024)]
    [InlineData("photo.jpg", "video/mp4", 1024)]
    [InlineData("video.mp4", "image/jpeg", 1024)]
    [InlineData("photo.jpg", "image/jpeg", 0)]
    [InlineData("photo.jpg", "image/jpeg", PhotoUploadRules.MaxFileLength + 1)]
    public void ValidateFile_RejectsUnsupportedTypeOrSize(string fileName, string contentType, long length)
    {
        Assert.Throws<InvalidOperationException>(
            () => PhotoUploadRules.ValidateFile(fileName, contentType, length));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void IsValidBatchFileCount_EnforcesBatchLimit(int count, bool expected)
    {
        Assert.Equal(expected, PhotoUploadRules.IsValidBatchFileCount(count));
    }
}
