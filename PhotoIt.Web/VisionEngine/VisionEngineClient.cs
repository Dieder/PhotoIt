using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Options;

namespace PhotoIt.Web.VisionEngine;

public sealed class VisionEngineClient
{
    private readonly HttpClient _http;
    private readonly VisionEngineOptions _options;
    private readonly TokenCredential _credential;

    public VisionEngineClient(HttpClient http, IOptions<VisionEngineOptions> options)
    {
        _http = http;
        _options = options.Value;
        _credential = CreateCredential(_options);
        if (Uri.TryCreate(_options.BaseUrl, UriKind.Absolute, out var baseUri) &&
            baseUri.Scheme == Uri.UriSchemeHttps &&
            string.IsNullOrEmpty(baseUri.UserInfo))
        {
            _http.BaseAddress = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/");
        }
    }

    public bool IsConfigured => _options.IsConfigured;

    public async Task<IReadOnlyList<BlobImageReference>> UploadInputsAsync(
        IEnumerable<(string FileName, string ContentType, byte[] Content)> files,
        CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        foreach (var (fileName, contentType, content) in files)
        {
            var part = new ByteArrayContent(content);
            part.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(part, "files", fileName);
        }

        using var request = await CreateRequestAsync(HttpMethod.Post, "api/image-tasks/inputs", VisionEngineRequestStage.InputUpload, ct);
        request.Content = form;
        using var response = await SendAsync(request, VisionEngineRequestStage.InputUpload, ct);
        EnsureSuccess(response, VisionEngineRequestStage.InputUpload);
        return await ReadJsonAsync<List<BlobImageReference>>(response, VisionEngineRequestStage.InputUpload, ct);
    }

    public async Task<ImageTaskStatus> SubmitAsync(ImageTaskSubmission submission, CancellationToken ct)
    {
        using var request = await CreateRequestAsync(HttpMethod.Post, "api/image-tasks", VisionEngineRequestStage.TaskSubmission, ct);
        request.Content = JsonContent.Create(submission, options: VisionEngineJson.Options);
        using var response = await SendAsync(request, VisionEngineRequestStage.TaskSubmission, ct);
        EnsureSuccess(response, VisionEngineRequestStage.TaskSubmission);
        return await ReadJsonAsync<ImageTaskStatus>(response, VisionEngineRequestStage.TaskSubmission, ct);
    }

    public async Task<ImageTaskStatus?> GetStatusAsync(string taskId, CancellationToken ct)
    {
        using var request = await CreateRequestAsync(HttpMethod.Get, $"api/image-tasks/{Uri.EscapeDataString(taskId)}", VisionEngineRequestStage.StatusPolling, ct);
        using var response = await SendAsync(request, VisionEngineRequestStage.StatusPolling, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;

        EnsureSuccess(response, VisionEngineRequestStage.StatusPolling);
        return await ReadJsonAsync<ImageTaskStatus>(response, VisionEngineRequestStage.StatusPolling, ct);
    }

    public async Task<(byte[] Content, string ContentType)> DownloadOutputAsync(string taskId, int outputIndex, CancellationToken ct)
    {
        using var request = await CreateRequestAsync(HttpMethod.Get, $"api/image-tasks/{Uri.EscapeDataString(taskId)}/outputs/{outputIndex}", VisionEngineRequestStage.OutputDownload, ct);
        using var response = await SendAsync(request, VisionEngineRequestStage.OutputDownload, ct);
        EnsureSuccess(response, VisionEngineRequestStage.OutputDownload);
        return (
            await ReadBytesAsync(response, VisionEngineRequestStage.OutputDownload, ct),
            response.Content.Headers.ContentType?.MediaType ?? "image/png");
    }

    private async Task<HttpRequestMessage> CreateRequestAsync(
        HttpMethod method,
        string path,
        VisionEngineRequestStage stage,
        CancellationToken ct)
    {
        if (!_options.IsConfigured)
            throw new VisionEngineException(stage, VisionEngineFailureKind.Configuration);

        AccessToken token;
        try
        {
            token = await _credential.GetTokenAsync(new TokenRequestContext([_options.Scope!]), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new VisionEngineException(stage, VisionEngineFailureKind.Authentication, innerException: exception);
        }

        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        VisionEngineRequestStage stage,
        CancellationToken ct)
    {
        try
        {
            return await _http.SendAsync(request, ct);
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            throw new VisionEngineException(stage, VisionEngineFailureKind.Timeout, innerException: exception);
        }
        catch (HttpRequestException exception)
        {
            throw new VisionEngineException(stage, VisionEngineFailureKind.Transport, innerException: exception);
        }
    }

    private static void EnsureSuccess(HttpResponseMessage response, VisionEngineRequestStage stage)
    {
        if (!response.IsSuccessStatusCode)
            throw new VisionEngineException(stage, VisionEngineFailureKind.HttpResponse, (int)response.StatusCode);
    }

    private static async Task<T> ReadJsonAsync<T>(
        HttpResponseMessage response,
        VisionEngineRequestStage stage,
        CancellationToken ct)
        where T : class
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(VisionEngineJson.Options, ct)
                ?? throw new JsonException("VisionEngine returned an empty JSON response.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw new VisionEngineException(stage, VisionEngineFailureKind.Timeout, innerException: exception);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new VisionEngineException(stage, VisionEngineFailureKind.InvalidResponse, innerException: exception);
        }
    }

    private static async Task<byte[]> ReadBytesAsync(HttpResponseMessage response, VisionEngineRequestStage stage, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw new VisionEngineException(stage, VisionEngineFailureKind.Timeout, innerException: exception);
        }
    }

    private static TokenCredential CreateCredential(VisionEngineOptions options) =>
        !string.IsNullOrWhiteSpace(options.ClientSecret)
        && !string.IsNullOrWhiteSpace(options.TenantId)
        && !string.IsNullOrWhiteSpace(options.ClientId)
            ? new ClientSecretCredential(options.TenantId, options.ClientId, options.ClientSecret)
            : new DefaultAzureCredential();
}

public enum VisionEngineRequestStage
{
    InputUpload,
    TaskSubmission,
    StatusPolling,
    OutputDownload
}

public enum VisionEngineFailureKind
{
    Configuration,
    Authentication,
    HttpResponse,
    Timeout,
    Transport,
    InvalidResponse
}

public sealed class VisionEngineException : Exception
{
    public VisionEngineException(
        VisionEngineRequestStage stage,
        VisionEngineFailureKind kind,
        int? statusCode = null,
        Exception? innerException = null)
        : base("A VisionEngine request failed.", innerException)
    {
        Stage = stage;
        Kind = kind;
        StatusCode = statusCode;
    }

    public VisionEngineRequestStage Stage { get; }
    public VisionEngineFailureKind Kind { get; }
    public int? StatusCode { get; }

    public string UserMessage => Kind switch
    {
        VisionEngineFailureKind.Configuration =>
            "AI photo editing is not configured correctly. Ask an administrator to check the VisionEngine settings.",
        VisionEngineFailureKind.Authentication =>
            "AI photo editing could not authenticate. Ask an administrator to verify the VisionEngine app credentials and API permission.",
        VisionEngineFailureKind.HttpResponse when StatusCode is 401 or 403 =>
            "AI photo editing is not authorized. Ask an administrator to verify the VisionEngine API permissions.",
        VisionEngineFailureKind.HttpResponse =>
            "The AI service could not complete the request. Please try again.",
        VisionEngineFailureKind.Timeout =>
            "The AI service timed out. Please try again.",
        VisionEngineFailureKind.Transport =>
            "The AI service could not be reached. Please try again.",
        VisionEngineFailureKind.InvalidResponse =>
            "The AI service returned an unexpected response. Ask an administrator to check its API contract.",
        _ => "The AI service could not complete the request. Please try again."
    };
}
