using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PhotoIt.Data;
using PhotoIt.Web.Components.Account;
using PhotoIt.Web.Data;
using PhotoIt.Web.Feedback;
using Xunit;

namespace PhotoIt.Web.Tests;

public sealed class AlbumFeedbackServiceTests
{
    [Fact]
    public async Task Reactions_AreAuthorizedScopedAndCanBeReplacedOrRemoved()
    {
        await using var factory = new TestContextFactory();
        await SeedAlbumAsync(factory);
        var (service, _) = CreateService(factory);
        var user = AuthenticatedUser("reactor");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetReactionsAsync(AnonymousUser(), "shared-album", "family", 321));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetReactionsAsync(user, "another-album", "family", 321));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.ToggleReactionAsync(user, "shared-album", "photo-from-another-album", "love-it", "family", 321));

        await service.ToggleReactionAsync(user, "shared-album", "photo-1", "love-it", "family", 321);
        await service.ToggleReactionAsync(user, "shared-album", "photo-1", "amazing", "family", 321);

        var replaced = Assert.Single(await service.GetReactionsAsync(user, "shared-album", "family", 321));
        Assert.Equal("amazing", replaced.SelectedReactionType);
        var reaction = Assert.Single(replaced.Reactions);
        Assert.Equal("amazing", reaction.ReactionType);
        Assert.Equal(1, reaction.Count);
        Assert.Equal(["Guest"], reaction.ReactorNames);
        Assert.True(reaction.IsSelected);

        await service.ToggleReactionAsync(user, "shared-album", "photo-1", "amazing", "family", 321);

        Assert.Empty(await service.GetReactionsAsync(user, "shared-album", "family", 321));
        await using var db = (TestAlbumWebContext)factory.CreateDbContext();
        Assert.Empty(await db.AlbumPhotoReactions.ToListAsync());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ToggleReactionAsync(user, "shared-album", "photo-1", "unapproved", "family", 321));
    }

    [Fact]
    public async Task ReactionIdentityIsStableAndDoesNotUseDisplayName()
    {
        await using var factory = new TestContextFactory();
        await SeedAlbumAsync(factory);
        var (service, _) = CreateService(factory);

        await service.ToggleReactionAsync(AuthenticatedUser("reactor"), "shared-album", "photo-1", "love-it", "family", 321);
        await service.ToggleReactionAsync(AuthenticatedUser("second-reactor"), "shared-album", "photo-1", "love-it", "family", 321);

        await using var db = (TestAlbumWebContext)factory.CreateDbContext();
        var reactions = await db.AlbumPhotoReactions.OrderBy(item => item.ActorId).ToListAsync();
        Assert.Equal(2, reactions.Count);
        Assert.Equal(new[] { "reactor", "second-reactor" }, reactions.Select(item => item.ActorId).OrderBy(id => id));
        Assert.Equal(2, reactions.Select(item => item.Id).Distinct().Count());
        Assert.All(reactions, item => Assert.Equal("Guest", item.ActorDisplayName));
    }

    [Fact]
    public async Task GuestbookAllowsAnonymousReadsAndAuthenticatedBoundedWritesWithoutEmailDisclosure()
    {
        await using var factory = new TestContextFactory();
        await SeedAlbumAsync(factory);
        var (service, _) = CreateService(factory);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.AddGuestbookNoteAsync(AnonymousUser(), "shared-album", "hello", "family", 321));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetGuestbookAsync("shared-album", "wrong-link", 321));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AddGuestbookNoteAsync(AuthenticatedUser("reactor"), "shared-album", "  ", "family", 321));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AddGuestbookNoteAsync(AuthenticatedUser("reactor"), "shared-album", new string('x', 501), "family", 321));

        var noteText = new string('x', 500);
        var addedNote = await service.AddGuestbookNoteAsync(
            AuthenticatedUser("legacy-user"),
            "shared-album",
            noteText,
            "family",
            321);
        await service.AddGuestbookNoteAsync(
            AuthenticatedUser("email-name"),
            "shared-album",
            "A second note",
            "family",
            321);

        var notes = await service.GetGuestbookAsync("shared-album", "family", 321);
        Assert.Equal(2, notes.Count);
        var note = notes.Single(item => item.Text == noteText);
        Assert.Equal("PhotoIt member", note.AuthorDisplayName);
        Assert.Equal(noteText, note.Text);
        Assert.DoesNotContain("@", note.AuthorDisplayName);
        Assert.Equal(note, addedNote);
        Assert.All(notes, item =>
        {
            Assert.Equal("PhotoIt member", item.AuthorDisplayName);
            Assert.DoesNotContain("@", item.AuthorDisplayName);
        });

        await using var db = (TestAlbumWebContext)factory.CreateDbContext();
        var stored = (await db.AlbumGuestbookEntries.ToListAsync()).Single(item => item.AuthorId == "legacy-user");
        Assert.Equal("legacy-user", stored.AuthorId);
        Assert.Equal("PhotoIt member", stored.AuthorDisplayName);
    }

    [Fact]
    public void ReactionsContainTheThirteenApprovedOptions()
    {
        Assert.Equal(13, AlbumReactionCatalog.All.Count);
        Assert.Equal("🤑", AlbumReactionCatalog.Get("crazy")?.Emoji);
        Assert.All(AlbumReactionCatalog.All, option => Assert.True(AlbumReactionCatalog.Contains(option.Id)));
        Assert.False(AlbumReactionCatalog.Contains("unapproved"));
    }

    [Theory]
    [InlineData("/sharedalbum/family/321", true)]
    [InlineData("~/sharedalbum/family/321", true)]
    [InlineData("//attacker.invalid/redirect", false)]
    [InlineData("/\\attacker.invalid/redirect", false)]
    [InlineData("/sharedalbum/../Account/Login", true)]
    [InlineData("https://attacker.invalid/", false)]
    [InlineData("sharedalbum/family/321", false)]
    public void ReturnUrlValidatorAcceptsOnlyLocalRootedPaths(string returnUrl, bool expected)
    {
        Assert.Equal(expected, LocalReturnUrlValidator.IsLocal(returnUrl));
        if (!expected)
            Assert.Equal("/", LocalReturnUrlValidator.Normalize(returnUrl));
    }

    private static (AlbumFeedbackService Service, AlbumCatalog AlbumCatalog) CreateService(TestContextFactory factory)
    {
        var albumCatalog = new AlbumCatalog(factory);
        return (
            new AlbumFeedbackService(factory, albumCatalog, new AlbumFeedbackCatalog(factory)),
            albumCatalog);
    }

    private static async Task SeedAlbumAsync(TestContextFactory factory)
    {
        await using var db = (TestAlbumWebContext)factory.CreateDbContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "reactor", Email = "reactor@example.invalid", DisplayName = "Guest" },
            new ApplicationUser { Id = "second-reactor", Email = "second@example.invalid", DisplayName = "Guest" },
            new ApplicationUser { Id = "legacy-user", Email = "private@example.invalid" },
            new ApplicationUser { Id = "email-name", Email = "email-name@example.invalid", DisplayName = "email-name@example.invalid" });
        db.Albums.AddRange(
            new Album { Id = "shared-album", UserId = "owner@example.invalid", ShareSlug = "family", ShareSeed = 321 },
            new Album { Id = "other-album", UserId = "other@example.invalid", ShareSlug = "other", ShareSeed = 456 });
        db.AlbumPhotos.AddRange(
            new AlbumPhoto { Id = "photo-1", AlbumId = "shared-album", UserId = "owner@example.invalid" },
            new AlbumPhoto { Id = "photo-from-another-album", AlbumId = "other-album", UserId = "other@example.invalid" });
        await db.SaveChangesAsync();
    }

    private static ClaimsPrincipal AuthenticatedUser(string userId) =>
        new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId)],
            authenticationType: "test"));

    private static ClaimsPrincipal AnonymousUser() => new(new ClaimsIdentity());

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
