using System.Text.Json;
using PhotoIt.Data;

namespace PhotoIt.Data.Tests;

public sealed class PageTransitionTests
{
    [Fact]
    public void LegacyDocumentsInheritAnAlbumDefaultOfNone()
    {
        var album = JsonSerializer.Deserialize<Album>("{}")!;
        var page = JsonSerializer.Deserialize<LayoutPage>("{}")!;
        Assert.Equal(PageTransition.None, album.DefaultPageTransition);
        Assert.Null(page.Transition);
        Assert.Equal(PageTransition.None, PageTransitions.ForNavigation(album.DefaultPageTransition, [page], 2, 3));
    }

    [Fact]
    public void NavigationUsesTheSameOutgoingEdgeInBothDirections()
    {
        var pages = new[]
        {
            new LayoutPage { Transition = PageTransition.Curtain },
            new LayoutPage { Transition = PageTransition.None },
            new LayoutPage(),
        };
        Assert.Equal(PageTransition.Sliding, PageTransitions.ForNavigation(PageTransition.Sliding, pages, 1, 2));
        Assert.Equal(PageTransition.Curtain, PageTransitions.ForNavigation(PageTransition.Sliding, pages, 2, 3));
        Assert.Equal(PageTransition.Curtain, PageTransitions.ForNavigation(PageTransition.Sliding, pages, 3, 2));
        Assert.Equal(PageTransition.None, PageTransitions.ForNavigation(PageTransition.Sliding, pages, 3, 4));
        Assert.Equal(PageTransition.None, PageTransitions.ForNavigation(PageTransition.Sliding, pages, 4, 3));
        Assert.Equal(PageTransition.Sliding, PageTransitions.ForNavigation(PageTransition.Sliding, pages, 4, 5));
        Assert.Equal(PageTransition.Sliding, PageTransitions.ForNavigation(PageTransition.Sliding, pages, 5, 4));
        Assert.Equal(PageTransition.None, PageTransitions.ForNavigation(PageTransition.Sliding, pages, 4, 4));
    }

    [Fact]
    public void GraphUpdatesPreserveOverridesIncludingExplicitNoneAndInheritance()
    {
        var album = new Album();
        AlbumGraphUpdater.CopyInto(album, new Album { DefaultPageTransition = PageTransition.Circular });
        Assert.Equal(PageTransition.Circular, album.DefaultPageTransition);
        var target = new ViewableAlbumLayout { Pages = [new LayoutPage { Number = 1 }] };
        var source = new ViewableAlbumLayout { Pages = [new LayoutPage { Number = 1, Transition = PageTransition.None }] };
        LayoutGraphUpdater.CopyInto(target, source);
        Assert.Equal(PageTransition.None, target.Pages[0].Transition);
        source.Pages[0].Transition = null;
        LayoutGraphUpdater.CopyInto(target, source);
        Assert.Null(target.Pages[0].Transition);
    }
}
