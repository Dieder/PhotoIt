using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using PhotoIt.Data;
using PhotoIt.Web.Data;
using Xunit;

namespace PhotoIt.Web.Tests;

public sealed class AlbumHomeSummaryTests
{
    [Fact]
    public async Task HomeSummary_UsesOnlyVisibleOwnedAlbumsAndOwnedOriginalPhotos()
    {
        await using var factory = new TestContextFactory();
        await using (var context = (TestAlbumWebContext)factory.CreateDbContext())
        {
            context.Albums.AddRange(
                new Album { Id = "recent", Name = "Recent", UserId = "owner", UpdatedUtc = DateTime.UtcNow },
                new Album { Id = "older", Name = "Older", UserId = "owner", UpdatedUtc = DateTime.UtcNow.AddDays(-1) },
                new Album { Id = "hidden", Name = "Hidden", UserId = "owner", IsHidden = true },
                new Album { Id = "another-owner", Name = "Private", UserId = "someone-else" });
            context.AlbumPhotos.AddRange(
                new AlbumPhoto { Id = "recent-photo", AlbumId = "recent", UserId = "owner", OriginalFileName = "recent.jpg", ContentType = "image/jpeg", Length = 1_048_576 },
                new AlbumPhoto { Id = "older-photo", AlbumId = "older", UserId = "owner", OriginalFileName = "older.jpg", ContentType = "image/jpeg", Length = 512 },
                new AlbumPhoto { Id = "pending", AlbumId = "recent", UserId = "owner", OriginalFileName = "edit.jpg", ContentType = "image/jpeg", Length = 77, IsPendingEdit = true },
                new AlbumPhoto { Id = "video", AlbumId = "recent", UserId = "owner", OriginalFileName = "clip.mp4", ContentType = "video/mp4", Length = 900 },
                new AlbumPhoto { Id = "foreign-photo", AlbumId = "recent", UserId = "someone-else", OriginalFileName = "private.jpg", ContentType = "image/jpeg", Length = 50_000 },
                new AlbumPhoto { Id = "hidden-photo", AlbumId = "hidden", UserId = "owner", OriginalFileName = "hidden.jpg", ContentType = "image/jpeg", Length = 70_000 });
            context.ViewableAlbumLayouts.Add(new ViewableAlbumLayout
            {
                AlbumId = "recent",
                CoverPhotoId = "recent-photo"
            });
            await context.SaveChangesAsync();
        }

        var summary = await new AlbumCatalog(factory).GetHomeSummaryAsync("owner", recentAlbumLimit: 1);

        Assert.Equal(2, summary.AlbumCount);
        Assert.Equal(2, summary.PhotoCount);
        Assert.Equal(1_049_088, summary.OriginalPhotoBytes);
        var recent = Assert.Single(summary.RecentAlbums);
        Assert.Equal("recent", recent.Id);
        Assert.Equal("recent-photo", recent.CoverPhotoId);
    }

    [Fact]
    public async Task HomeSummary_WithNoOwnedAlbums_ReturnsZeroStatsAndNoRecentAlbums()
    {
        await using var factory = new TestContextFactory();
        await using (var context = (TestAlbumWebContext)factory.CreateDbContext())
        {
            context.Albums.Add(new Album { Id = "other", UserId = "someone-else" });
            await context.SaveChangesAsync();
        }

        var summary = await new AlbumCatalog(factory).GetHomeSummaryAsync("owner");

        Assert.Equal(0, summary.AlbumCount);
        Assert.Equal(0, summary.PhotoCount);
        Assert.Equal(0, summary.OriginalPhotoBytes);
        Assert.Empty(summary.RecentAlbums);
    }

    [Fact]
    public async Task HomeSummary_DoesNotExposeForeignCoverPhoto()
    {
        await using var factory = new TestContextFactory();
        await using (var context = (TestAlbumWebContext)factory.CreateDbContext())
        {
            context.Albums.Add(new Album { Id = "owned", UserId = "owner" });
            context.AlbumPhotos.Add(new AlbumPhoto
            {
                Id = "foreign-cover",
                AlbumId = "owned",
                UserId = "someone-else",
                OriginalFileName = "private.jpg",
                ContentType = "image/jpeg",
                Length = 500
            });
            context.ViewableAlbumLayouts.Add(new ViewableAlbumLayout
            {
                AlbumId = "owned",
                CoverPhotoId = "foreign-cover"
            });
            await context.SaveChangesAsync();
        }

        var summary = await new AlbumCatalog(factory).GetHomeSummaryAsync("owner");

        Assert.Null(Assert.Single(summary.RecentAlbums).CoverPhotoId);
        Assert.Equal(0, summary.PhotoCount);
        Assert.Equal(0, summary.OriginalPhotoBytes);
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
