using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PhotoIt.Data;
using PhotoIt.Web.Data;

namespace PhotoIt.Web.Feedback;

public sealed record PhotoReactionView(
    string PhotoId,
    string ReactionType,
    string Emoji,
    string Title,
    int Count,
    IReadOnlyList<string> ReactorNames,
    bool IsSelected);

public sealed record PhotoFeedbackView(
    string PhotoId,
    string? SelectedReactionType,
    IReadOnlyList<PhotoReactionView> Reactions);

public sealed record GuestbookNoteView(string AuthorDisplayName, string Text, DateTime CreatedUtc);

public sealed class AlbumFeedbackService(
    IPhotoItContextFactory contextFactory,
    AlbumCatalog albumCatalog,
    AlbumFeedbackCatalog feedbackCatalog)
{
    public async Task<IReadOnlyList<PhotoFeedbackView>> GetReactionsAsync(
        ClaimsPrincipal principal,
        string albumId,
        string? shareSlug,
        int shareSeed,
        CancellationToken ct = default)
    {
        var user = await GetAuthenticatedUserAsync(principal, ct);
        var album = await GetAccessibleAlbumAsync(user, albumId, shareSlug, shareSeed, ct);
        var records = await feedbackCatalog.ListReactionsAsync(album.Id, ct);

        return records
            .GroupBy(record => record.PhotoId, StringComparer.Ordinal)
            .Select(photoGroup =>
            {
                var selectedReaction = photoGroup
                    .FirstOrDefault(record => record.ActorId == user.Id)?.ReactionType;
                var summaries = photoGroup
                    .GroupBy(record => record.ReactionType, StringComparer.Ordinal)
                    .Select(reactionGroup =>
                    {
                        var option = AlbumReactionCatalog.Get(reactionGroup.Key);
                        if (option is null)
                            return null;

                        return new PhotoReactionView(
                            photoGroup.Key,
                            option.Id,
                            option.Emoji,
                            option.Title,
                            reactionGroup.Count(),
                            reactionGroup.Select(record => record.ActorDisplayName)
                                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                                .ToArray(),
                            string.Equals(selectedReaction, option.Id, StringComparison.Ordinal));
                    })
                    .Where(summary => summary is not null)
                    .Cast<PhotoReactionView>()
                    .OrderBy(summary => summary.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();

                return new PhotoFeedbackView(photoGroup.Key, selectedReaction, summaries);
            })
            .ToArray();
    }

    public async Task ToggleReactionAsync(
        ClaimsPrincipal principal,
        string albumId,
        string photoId,
        string reactionType,
        string? shareSlug,
        int shareSeed,
        CancellationToken ct = default)
    {
        var user = await GetAuthenticatedUserAsync(principal, ct);
        var album = await GetAccessibleAlbumAsync(user, albumId, shareSlug, shareSeed, ct);
        await feedbackCatalog.ToggleReactionAsync(
            album.Id,
            photoId,
            user.Id,
            GetPublicDisplayName(user),
            reactionType,
            ct);
    }

    public async Task<IReadOnlyList<GuestbookNoteView>> GetGuestbookAsync(
        string albumId,
        string shareSlug,
        int shareSeed,
        CancellationToken ct = default)
    {
        var album = await GetSharedAlbumAsync(albumId, shareSlug, shareSeed, ct);
        var entries = await feedbackCatalog.ListGuestbookEntriesAsync(album.Id, ct);
        return entries
            .Select(entry => new GuestbookNoteView(
                GetPublicDisplayName(entry.AuthorDisplayName),
                entry.Text,
                entry.CreatedUtc))
            .ToArray();
    }

    public async Task<GuestbookNoteView> AddGuestbookNoteAsync(
        ClaimsPrincipal principal,
        string albumId,
        string text,
        string? shareSlug,
        int shareSeed,
        CancellationToken ct = default)
    {
        var user = await GetAuthenticatedUserAsync(principal, ct);
        var album = await GetAccessibleAlbumAsync(user, albumId, shareSlug, shareSeed, ct);
        var entry = await feedbackCatalog.AddGuestbookEntryAsync(
            album.Id,
            user.Id,
            GetPublicDisplayName(user),
            text,
            ct);
        return new GuestbookNoteView(
            GetPublicDisplayName(entry.AuthorDisplayName),
            entry.Text,
            entry.CreatedUtc);
    }

    private async Task<ApplicationUser> GetAuthenticatedUserAsync(
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        if (principal.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("Sign in to use album feedback.");

        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            throw new UnauthorizedAccessException("Your account could not be verified.");

        await using var db = contextFactory.CreateDbContext();
        var user = await db.Set<ApplicationUser>().AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == userId, ct);
        return user ?? throw new UnauthorizedAccessException("Your account could not be verified.");
    }

    private async Task<Album> GetAccessibleAlbumAsync(
        ApplicationUser user,
        string albumId,
        string? shareSlug,
        int shareSeed,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(shareSlug) && shareSeed > 0)
        {
            var sharedAlbum = await albumCatalog.GetSharedAsync(shareSlug, shareSeed, ct);
            if (sharedAlbum?.Id == albumId)
                return sharedAlbum;
        }

        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            var ownedAlbum = await albumCatalog.GetOwnedAsync(user.Email, albumId, ct);
            if (ownedAlbum is not null)
                return ownedAlbum;
        }

        throw new UnauthorizedAccessException("You do not have access to this album.");
    }

    private async Task<Album> GetSharedAlbumAsync(
        string albumId,
        string shareSlug,
        int shareSeed,
        CancellationToken ct)
    {
        if (shareSeed <= 0 || string.IsNullOrWhiteSpace(shareSlug))
            throw new UnauthorizedAccessException("A valid album share link is required.");

        var album = await albumCatalog.GetSharedAsync(shareSlug, shareSeed, ct);
        if (album?.Id != albumId)
            throw new UnauthorizedAccessException("A valid album share link is required.");
        return album;
    }

    private static string GetPublicDisplayName(ApplicationUser user) =>
        string.IsNullOrWhiteSpace(user.DisplayName) || user.DisplayName.Contains('@')
            ? "PhotoIt member"
            : user.DisplayName.Trim();

    private static string GetPublicDisplayName(string? displayName) =>
        string.IsNullOrWhiteSpace(displayName) || displayName.Contains('@')
            ? "PhotoIt member"
            : displayName.Trim();
}
