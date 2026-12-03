using System.Collections;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhotoIt.Data;
using PhotoIt.Web.Components.Pages;
using Xunit;

namespace PhotoIt.Web.Tests;

public class AlbumDetailsTests
{
    [Fact]
    public async Task PageRendersAlbumHierarchyAndHidesStorageFolderName()
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<AlbumDetailsRenderHost>()).ToHtmlString());

        Assert.Contains("Manage Photo Album", html);
        Assert.Contains("Travel Album", html);
        Assert.Contains("Search photos", html);
        Assert.Contains("Album Details", html);
        Assert.Contains("Travelers", html);
        Assert.Contains("Created", html);
        Assert.Contains("Last updated", html);
        Assert.DoesNotContain("opaque-folder-id", html);
        Assert.Equal(1, html.Split("Sample trip", StringSplitOptions.None).Length - 1);
        Assert.True(html.IndexOf("Manage Photo Album", StringComparison.Ordinal)
            < html.IndexOf("Sample trip", StringComparison.Ordinal));
        Assert.True(html.IndexOf("Search photos", StringComparison.Ordinal)
            < html.IndexOf("Album Details", StringComparison.Ordinal));
    }

    private sealed class AlbumDetailsRenderHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var page = new AlbumDetails();
            SetField(page, "album", CreateAlbum());
            SetField(page, "isLoading", false);
            SetField(page, "hasLayout", true);
            typeof(AlbumDetails).GetMethod("BuildRenderTree", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [builder]);
        }

        private static Album CreateAlbum()
        {
            var album = new Album();
            SetProperty(album, nameof(Album.Id), "album-id");
            SetProperty(album, nameof(Album.Name), "Sample trip");
            SetProperty(album, nameof(Album.ImageFolderName), "opaque-folder-id");
            SetProperty(album, nameof(Album.AlbumType), "travel");
            SetProperty(album, nameof(Album.FullDescription), "A short trip description.");
            SetProperty(album, nameof(Album.CreatedUtc), DateTime.UtcNow);
            SetProperty(album, nameof(Album.UpdatedUtc), DateTime.UtcNow);

            var metadata = new List<AlbumMetadataValue>
            {
                new()
                {
                    FieldId = AlbumTypeCatalog.GetMetadataKey("travel", "travelers"),
                    Value = "Alex and Sam"
                }
            };
            var metadataProperty = typeof(Album).GetProperty(nameof(Album.Metadata))!;
            if (metadataProperty.PropertyType.IsInstanceOfType(metadata))
            {
                metadataProperty.SetValue(album, metadata);
            }
            else if (Activator.CreateInstance(metadataProperty.PropertyType) is IList collection)
            {
                collection.Add(metadata[0]);
                metadataProperty.SetValue(album, collection);
            }
            else
            {
                throw new InvalidOperationException("Album metadata collection cannot be initialized for the renderer test.");
            }

            return album;
        }

        private static void SetProperty(object instance, string name, object value) =>
            typeof(Album).GetProperty(name, BindingFlags.Instance | BindingFlags.Public)!
                .SetValue(instance, value);

        private static void SetField(object instance, string name, object value) =>
            typeof(AlbumDetails).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(instance, value);
    }
}
