using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhotoIt.Data;
using PhotoIt.Web.Components;
using Xunit;

namespace PhotoIt.Web.Tests;

public class PhotoBusyIndicatorTests
{
    [Fact]
    public void SelectionUsesOnlyAvailableThumbnailsFromTheCurrentAlbumAndIsBounded()
    {
        var photos = new List<AlbumPhoto>
        {
            Photo("other", "other-album"),
            Photo("missing", "album", thumbnail: null),
            Photo("unavailable", "album", unavailable: true),
            Photo("video", "album", contentType: "video/mp4"),
            Photo("a b", "album"),
            Photo("a b", "album"),
            Photo("b", "album"),
            Photo("c", "album"),
            Photo("d", "album"),
            Photo("e", "album")
        };

        var result = PhotoBusyThumbnails.Select("album", photos);

        Assert.Equal(new[]
        {
            "/albums/album/photos/a%20b/thumbnail",
            "/albums/album/photos/b/thumbnail",
            "/albums/album/photos/c/thumbnail",
            "/albums/album/photos/d/thumbnail"
        }, result);
    }

    [Fact]
    public async Task BusyIndicatorRendersStatusAndOnlyFourDecorativeImages()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = await renderer.RenderComponentAsync<PhotoBusyIndicator>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(PhotoBusyIndicator.Busy)] = true,
                    [nameof(PhotoBusyIndicator.Status)] = "Saving chapter…",
                    [nameof(PhotoBusyIndicator.ThumbnailUrls)] = new[] { "/one", "/two", "/three", "/four", "/five" }
                }));
            return component.ToHtmlString();
        });

        Assert.Contains("role=\"status\"", html);
        Assert.Contains("Saving chapter", html);
        Assert.Contains("src=\"/four\"", html);
        Assert.DoesNotContain("src=\"/five\"", html);

        var idle = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PhotoBusyIndicator>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(PhotoBusyIndicator.Busy)] = false }))).ToHtmlString());
        Assert.DoesNotContain("role=\"status\"", idle);
    }

    private static AlbumPhoto Photo(string id, string albumId, string? thumbnail = "thumb",
        bool unavailable = false, string contentType = "image/jpeg") => new()
    {
        Id = id,
        AlbumId = albumId,
        ThumbnailBlobName = thumbnail,
        ThumbnailUnavailable = unavailable,
        ContentType = contentType
    };
}
