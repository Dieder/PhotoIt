using Xunit;

namespace PhotoIt.Web.Tests;

public sealed class PhotoStorageInfrastructureTests
{
    [Fact]
    public void DeploymentAlwaysConfiguresThePhotoItStorageAccount()
    {
        var repositoryRoot = FindRepositoryRoot();
        var template = File.ReadAllText(Path.Combine(repositoryRoot, "infra", "main.bicep"));

        Assert.Contains("AzureStorage__AccountName: photoStorageAccountName", template, StringComparison.Ordinal);
        Assert.Contains(
            "AzureStorage__AccountUri: 'https://${photoStorageAccountName}.blob.${environment().suffixes.storage}/'",
            template,
            StringComparison.Ordinal);
        Assert.DoesNotContain("usePhotoStorage", template, StringComparison.Ordinal);
        Assert.DoesNotContain("saaiagentsworkflow", template, StringComparison.OrdinalIgnoreCase);

        var workflow = File.ReadAllText(Path.Combine(repositoryRoot, ".github", "workflows", "cd.yml"));
        Assert.DoesNotContain("PHOTO_STORAGE_CUTOVER", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("usePhotoStorage", workflow, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "infra", "main.bicep")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate infra/main.bicep from the test output directory.");
    }
}
