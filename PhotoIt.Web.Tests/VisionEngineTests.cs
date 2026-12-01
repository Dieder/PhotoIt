using System.Reflection;
using System.Text.Json;
using System.IO;
using Microsoft.AspNetCore.Http;
using PhotoIt.Web.Components.Pages;
using PhotoIt.Web.VisionEngine;
using Xunit;

namespace PhotoIt.Web.Tests;

public sealed class VisionEngineTests
{
    [Fact]
    public void PhotoEditDefaultsToFreeEdit()
    {
        var selectedOperation = typeof(PhotoEdit).GetField("selectedOperation", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(selectedOperation);
        Assert.Equal(ImageTaskOperation.Free, selectedOperation.GetValue(new PhotoEdit()));
    }

    [Theory]
    [InlineData(null, "scope", "not configured")]
    [InlineData("not a URL", "scope", "invalid API endpoint")]
    [InlineData("http://vision.example", "scope", "invalid API endpoint")]
    [InlineData("https://vision.example", null, "not configured")]
    public void OptionsDescribeMissingOrInvalidConfiguration(string? baseUrl, string? scope, string expectedMessage)
    {
        var options = new VisionEngineOptions
        {
            BaseUrl = baseUrl,
            Scope = scope
        };

        Assert.False(options.IsConfigured);
        Assert.Contains(expectedMessage, options.ConfigurationError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OptionsRejectDelegatedScopeForTheAppCredentialFlow()
    {
        var options = new VisionEngineOptions
        {
            BaseUrl = "https://vision.example",
            Scope = "api://vision-api/access_as_user"
        };

        Assert.False(options.IsConfigured);
        Assert.Contains("invalid API scope", options.ConfigurationError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AppSettingsUseTheApplicationScope()
    {
        var settingsPath = FindRepositoryFile(Path.Combine("PhotoIt.Web", "appsettings.json"));
        using var document = JsonDocument.Parse(File.ReadAllText(settingsPath));

        var scope = document.RootElement
            .GetProperty("VisionEngine")
            .GetProperty("Scope")
            .GetString();

        Assert.EndsWith("/.default", scope, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ClientCredentialHttpFailuresHaveSafeActionableMessages()
    {
        var unauthorized = new VisionEngineException(
            VisionEngineRequestStage.TaskSubmission,
            VisionEngineFailureKind.HttpResponse,
            StatusCodes.Status403Forbidden);
        var remoteFailure = new VisionEngineException(
            VisionEngineRequestStage.StatusPolling,
            VisionEngineFailureKind.HttpResponse,
            StatusCodes.Status500InternalServerError);
        var invalidResponse = new VisionEngineException(
            VisionEngineRequestStage.InputUpload,
            VisionEngineFailureKind.InvalidResponse);

        Assert.Contains("API permissions", unauthorized.UserMessage, StringComparison.Ordinal);
        Assert.Contains("try again", remoteFailure.UserMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("API contract", invalidResponse.UserMessage, StringComparison.Ordinal);
        Assert.Equal(StatusCodes.Status403Forbidden, unauthorized.StatusCode);
        Assert.DoesNotContain("raw response", unauthorized.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FreeOperationSerializesAsTheStringOperationName()
    {
        var submission = new ImageTaskSubmission
        {
            Operation = ImageTaskOperation.Free,
            Prompt = "make it brighter"
        };

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(submission, VisionEngineJson.Options));
        Assert.Equal("Free", document.RootElement.GetProperty("operation").GetString());
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
    }
}
