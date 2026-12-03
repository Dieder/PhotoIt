using System.Reflection;
using System.Text.Json;
using System.IO;
using System.Net;
using Azure.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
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
        Assert.Equal("The AI service could not complete the request. Please try again.", remoteFailure.UserMessage);
        Assert.Equal(StatusCodes.Status403Forbidden, unauthorized.StatusCode);
        Assert.DoesNotContain("raw response", unauthorized.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TokenAcquisitionFailureIsLoggedBeforeAnyOutboundRequest()
    {
        const string privateDetail = "credential-failure-detail";
        var logger = new CapturingLogger<VisionEngineClient>();
        var handler = new RecordingHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var http = new HttpClient(handler);
        var client = CreateClient(
            http,
            logger,
            new StubCredential(() => throw new InvalidOperationException(privateDetail)));

        var failure = await Assert.ThrowsAsync<VisionEngineException>(() =>
            client.SubmitAsync(new ImageTaskSubmission
            {
                Operation = ImageTaskOperation.Free,
                Prompt = "private prompt"
            }, CancellationToken.None));

        Assert.Equal(VisionEngineFailureKind.Authentication, failure.Kind);
        Assert.False(failure.OutboundRequestStarted);
        Assert.Equal(0, handler.RequestCount);
        var log = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(VisionEngineRequestStage.TaskSubmission, log.Properties["Stage"]);
        Assert.Equal(VisionEngineFailureKind.Authentication, log.Properties["FailureKind"]);
        Assert.Null(log.Properties["StatusCode"]);
        Assert.Equal(false, log.Properties["OutboundRequestStarted"]);
        Assert.DoesNotContain(privateDetail, logger.RenderedMessages);
        Assert.DoesNotContain("private prompt", logger.RenderedMessages);
    }

    [Fact]
    public async Task InvalidPromptIsLoggedAsSafePreflightFailure()
    {
        var clientLogger = new CapturingLogger<VisionEngineClient>();
        var handler = new RecordingHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var http = new HttpClient(handler);
        var client = CreateClient(
            http,
            clientLogger,
            new StubCredential(() => new AccessToken("token", DateTimeOffset.UtcNow.AddMinutes(5))));
        var options = Options.Create(new VisionEngineOptions
        {
            BaseUrl = "https://vision.example",
            Scope = "api://vision-api/.default"
        });
        var logger = new CapturingLogger<PhotoEditService>();
        var service = new PhotoEditService(client, options, null!, null!, null!, logger);

        var failure = await Assert.ThrowsAsync<PhotoEditException>(() =>
            service.RunAsync(
                "user",
                "album",
                "photo",
                ImageTaskOperation.Free,
                string.Empty,
                [],
                null,
                CancellationToken.None));

        Assert.NotEmpty(failure.Message);
        Assert.Equal(0, handler.RequestCount);
        var log = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(VisionEngineRequestStage.Validation, log.Properties["Stage"]);
        Assert.Equal(VisionEngineFailureKind.Validation, log.Properties["FailureKind"]);
        Assert.Equal("InvalidPrompt", log.Properties["ErrorCode"]);
        Assert.Equal(false, log.Properties["OutboundRequestStarted"]);
        Assert.Empty(clientLogger.Entries);
    }

    [Fact]
    public async Task InvalidUploadContentTypeIsLoggedBeforeTokenOrOutboundRequest()
    {
        var logger = new CapturingLogger<VisionEngineClient>();
        var handler = new RecordingHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var http = new HttpClient(handler);
        var client = CreateClient(
            http,
            logger,
            new StubCredential(() => throw new InvalidOperationException("token should not be requested")));

        var failure = await Assert.ThrowsAsync<VisionEngineException>(() =>
            client.UploadInputsAsync(
                [("photo.jpg", "invalid content type", [])],
                CancellationToken.None));

        Assert.Equal(VisionEngineRequestStage.InputUpload, failure.Stage);
        Assert.Equal(VisionEngineFailureKind.RequestConstruction, failure.Kind);
        Assert.False(failure.OutboundRequestStarted);
        Assert.Equal(0, handler.RequestCount);
        var log = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(VisionEngineRequestStage.InputUpload, log.Properties["Stage"]);
        Assert.Equal(VisionEngineFailureKind.RequestConstruction, log.Properties["FailureKind"]);
        Assert.Equal(false, log.Properties["OutboundRequestStarted"]);
    }

    [Fact]
    public async Task HttpFailureLogsSafeStatusAndConfirmsOutboundRequestStarted()
    {
        const string privateToken = "private-access-token";
        const string privatePrompt = "private prompt";
        var logger = new CapturingLogger<VisionEngineClient>();
        var handler = new RecordingHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)));
        using var http = new HttpClient(handler);
        var client = CreateClient(
            http,
            logger,
            new StubCredential(() => new AccessToken(privateToken, DateTimeOffset.UtcNow.AddMinutes(5))));

        var failure = await Assert.ThrowsAsync<VisionEngineException>(() =>
            client.SubmitAsync(new ImageTaskSubmission
            {
                Operation = ImageTaskOperation.Free,
                Prompt = privatePrompt
            }, CancellationToken.None));

        Assert.Equal(VisionEngineFailureKind.HttpResponse, failure.Kind);
        Assert.Equal((int)HttpStatusCode.BadGateway, failure.StatusCode);
        Assert.True(failure.OutboundRequestStarted);
        Assert.Equal(1, handler.RequestCount);
        var log = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(VisionEngineRequestStage.TaskSubmission, log.Properties["Stage"]);
        Assert.Equal(VisionEngineFailureKind.HttpResponse, log.Properties["FailureKind"]);
        Assert.Equal((int)HttpStatusCode.BadGateway, log.Properties["StatusCode"]);
        Assert.Equal(true, log.Properties["OutboundRequestStarted"]);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Information);
        Assert.DoesNotContain(privateToken, logger.RenderedMessages);
        Assert.DoesNotContain(privatePrompt, logger.RenderedMessages);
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

    private static VisionEngineClient CreateClient(
        HttpClient http,
        CapturingLogger<VisionEngineClient> logger,
        TokenCredential credential) =>
        new(
            http,
            Options.Create(new VisionEngineOptions
            {
                BaseUrl = "https://vision.example",
                Scope = "api://vision-api/.default"
            }),
            logger,
            credential);

    private sealed class StubCredential(Func<AccessToken> getToken) : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            getToken();

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(getToken());
    }

    private sealed class RecordingHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            return send(request, cancellationToken);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];
        public string RenderedMessages => string.Join(Environment.NewLine, Entries.Select(entry => entry.Message));

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var properties = state is IEnumerable<KeyValuePair<string, object?>> values
                ? values.ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<string, object?>();
            Entries.Add(new LogEntry(logLevel, formatter(state, exception), properties));
        }
    }

    private sealed record LogEntry(
        LogLevel Level,
        string Message,
        IReadOnlyDictionary<string, object?> Properties);
}
