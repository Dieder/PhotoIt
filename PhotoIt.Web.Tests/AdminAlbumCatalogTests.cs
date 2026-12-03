using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using PhotoIt.Data;
using PhotoIt.Web.Data;
using Xunit;

namespace PhotoIt.Web.Tests;

public sealed class AdminAlbumCatalogTests
{
    [Fact]
    public async Task TransitionSettingsRoundTripAndInvalidValuesAreRejected()
    {
        await using var factory = new TestContextFactory();
        await using (var context = (TestAlbumWebContext)factory.CreateDbContext())
        {
            context.Albums.Add(new Album
            {
                Id = "album", UserId = "owner",
                Chapters = [new AlbumChapter { Id = "chapter", Mode = AlbumChapterMode.ChapterWithPages }]
            });
            await context.SaveChangesAsync();
        }

        var catalog = new AlbumCatalog(factory);
        var album = (await catalog.GetAsync("album"))!;
        album.DefaultPageTransition = PageTransition.Sliding;
        Assert.True(await catalog.UpdateAsync(album));
        Assert.Equal(PageTransition.Sliding, (await catalog.GetAsync("album"))!.DefaultPageTransition);

        var layout = new ViewableAlbumLayout
        {
            AlbumId = "album",
            Pages = [new LayoutPage { Number = 1, ChapterId = "chapter", Transition = PageTransition.None }]
        };
        await catalog.SaveLayoutAsync(layout);
        Assert.Equal(PageTransition.None, (await catalog.GetLayoutAsync("album"))!.Pages[0].Transition);
        layout.Pages[0].Transition = PageTransition.Circular;
        await catalog.SaveLayoutAsync(layout);
        Assert.Equal(PageTransition.Circular, (await catalog.GetLayoutAsync("album"))!.Pages[0].Transition);
        layout.Pages[0].Transition = null;
        await catalog.SaveLayoutAsync(layout);
        Assert.Null((await catalog.GetLayoutAsync("album"))!.Pages[0].Transition);

        layout.Pages[0].Transition = (PageTransition)999;
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.SaveLayoutAsync(layout));
        album.DefaultPageTransition = (PageTransition)999;
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.UpdateAsync(album));
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.CreateAsync(album));
        Assert.Equal(PageTransition.Sliding, (await catalog.GetAsync("album"))!.DefaultPageTransition);
        Assert.Null((await catalog.GetLayoutAsync("album"))!.Pages[0].Transition);
    }

    [Fact]
    public async Task PublicAlbumList_HidesHiddenAlbums()
    {
        await using var factory = new TestContextFactory();
        await using (var context = (TestAlbumWebContext)factory.CreateDbContext())
        {
            context.Albums.AddRange(
                new Album { Id = "public", Name = "Public", UserId = "owner" },
                new Album { Id = "hidden", Name = "Hidden", UserId = "owner", IsHidden = true });
            await context.SaveChangesAsync();
        }

        var catalog = new AlbumCatalog(factory);

        var albums = await catalog.ListAsync();

        Assert.Single(albums);
        Assert.Equal("public", albums[0].Id);
    }

    [Fact]
    public async Task HiddenAlbum_IsNotAvailableThroughSharedLink()
    {
        await using var factory = new TestContextFactory();
        await using (var context = (TestAlbumWebContext)factory.CreateDbContext())
        {
            context.Albums.Add(new Album
            {
                Id = "hidden",
                UserId = "owner",
                ShareSlug = "owner",
                ShareSeed = 123,
                IsHidden = true
            });
            await context.SaveChangesAsync();
        }

        var catalog = new AlbumCatalog(factory);

        Assert.Null(await catalog.GetSharedAsync("owner", 123));
    }

    [Fact]
    public async Task SharedLinkView_UpdatesCountAndLastViewedDate()
    {
        await using var factory = new TestContextFactory();
        await using (var context = (TestAlbumWebContext)factory.CreateDbContext())
        {
            context.Albums.Add(new Album { Id = "album", UserId = "owner" });
            await context.SaveChangesAsync();
        }

        var catalog = new AlbumCatalog(factory);

        Assert.True(await catalog.RecordSharedLinkViewAsync("album"));

        await using var updatedContext = (TestAlbumWebContext)factory.CreateDbContext();
        var album = await updatedContext.Albums.SingleAsync(candidate => candidate.Id == "album");
        Assert.Equal(1, album.ViewCount);
        Assert.NotNull(album.LastViewedUtc);
    }

    private sealed class TestContextFactory : IPhotoItContextFactory, IAsyncDisposable
    {
        private readonly DbContextOptions<AlbumWebContext> _options =
            new DbContextOptionsBuilder<AlbumWebContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

        public DbContext CreateDbContext() => new TestAlbumWebContext(_options);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class TestAlbumWebContext(DbContextOptions<AlbumWebContext> options)
        : AlbumWebContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Ignore<IdentityUserPasskey<string>>();
            modelBuilder.Ignore<IdentityPasskeyData>();
        }
    }
}
