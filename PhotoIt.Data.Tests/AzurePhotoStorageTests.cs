using PhotoIt.Data;

namespace PhotoIt.Data.Tests;

public sealed class AzurePhotoStorageTests
{
    [Fact]
    public void Constructor_DoesNotRequireAReachableBlobEndpoint()
    {
        var options = new AzurePhotoStorageOptions(
            "testaccount",
            AccountUri: "http://127.0.0.1:1/",
            AccountKey: Convert.ToBase64String(new byte[32]));

        _ = new AzurePhotoStorage(options);
    }
}
