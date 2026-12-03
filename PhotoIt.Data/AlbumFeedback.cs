using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace PhotoIt.Data;

public sealed class AlbumPhotoReaction
{
    public string Id { get; set; } = string.Empty;
    public string AlbumId { get; set; } = string.Empty;
    public string PhotoId { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string ActorDisplayName { get; set; } = string.Empty;
    public string ReactionType { get; set; } = string.Empty;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public string? ETag { get; set; }

    public static string CreateId(string photoId, string actorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(photoId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        var source = Encoding.UTF8.GetBytes($"{photoId}\0{actorId}");
        return Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
    }
}

public sealed class AlbumGuestbookEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string AlbumId { get; set; } = string.Empty;
    public string AuthorId { get; set; } = string.Empty;
    public string AuthorDisplayName { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string? ETag { get; set; }
}

public sealed record AlbumReactionOption(string Id, string Emoji, string Title, string Description);

public static class AlbumReactionCatalog
{
    public static IReadOnlyList<AlbumReactionOption> All { get; } =
    [
        new("love-it", "❤️", "Love it", "Favorite photo"),
        new("stunning", "😍", "Stunning", "Beautiful shot"),
        new("amazing", "😮", "Amazing", "Impressive or surprising"),
        new("funny", "😂", "Funny", "Made me laugh"),
        new("great-moment", "🎉", "Great moment", "Celebration or memorable event"),
        new("want-to-visit", "📍", "Want to visit", "Inspires me to go there"),
        new("bucket-list", "🌟", "Bucket list", "Added to my wish list"),
        new("well-done", "👏", "Well done", "Great photography"),
        new("awesome", "🙌", "Awesome", "General appreciation"),
        new("wow", "🤩", "Wow", "Eye-catching photo"),
        new("sweet", "🥰", "Sweet", "Heartwarming moment"),
        new("epic", "🔥", "Epic", "Exceptional photo or experience"),
        new("crazy", "🤑", "Crazy", "An unbelievable or expensive experience")
    ];

    public static bool Contains(string? id) =>
        id is not null && All.Any(option => string.Equals(option.Id, id, StringComparison.Ordinal));

    public static AlbumReactionOption? Get(string? id) =>
        id is null ? null : All.FirstOrDefault(option => string.Equals(option.Id, id, StringComparison.Ordinal));
}

public sealed class AlbumFeedbackCatalog(IPhotoItContextFactory contextFactory)
{
    public const int GuestbookMaximumLength = 500;

    public async Task<IReadOnlyList<AlbumPhotoReaction>> ListReactionsAsync(
        string albumId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(albumId);
        await using var db = contextFactory.CreateDbContext();
        return await db.Set<AlbumPhotoReaction>().AsNoTracking()
            .Where(reaction => reaction.AlbumId == albumId)
            .ToListAsync(ct);
    }

    public async Task ToggleReactionAsync(
        string albumId,
        string photoId,
        string actorId,
        string actorDisplayName,
        string reactionType,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(albumId);
        ArgumentException.ThrowIfNullOrWhiteSpace(photoId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        if (!AlbumReactionCatalog.Contains(reactionType))
            throw new ArgumentException("Choose a supported reaction.", nameof(reactionType));

        await using var db = contextFactory.CreateDbContext();
        var photoExists = await db.Set<AlbumPhoto>().AsNoTracking().AnyAsync(
            photo => photo.AlbumId == albumId && photo.Id == photoId,
            ct);
        if (!photoExists)
            throw new KeyNotFoundException("The photo is not part of this album.");

        var reactionId = AlbumPhotoReaction.CreateId(photoId, actorId);
        var existing = await db.Set<AlbumPhotoReaction>().FirstOrDefaultAsync(
            reaction => reaction.AlbumId == albumId && reaction.Id == reactionId,
            ct);

        if (existing is null)
        {
            db.Set<AlbumPhotoReaction>().Add(new AlbumPhotoReaction
            {
                Id = reactionId,
                AlbumId = albumId,
                PhotoId = photoId,
                ActorId = actorId,
                ActorDisplayName = GetSafeDisplayName(actorDisplayName),
                ReactionType = reactionType,
                UpdatedUtc = DateTime.UtcNow
            });
        }
        else if (string.Equals(existing.ReactionType, reactionType, StringComparison.Ordinal))
        {
            db.Remove(existing);
        }
        else
        {
            existing.ReactionType = reactionType;
            existing.ActorDisplayName = GetSafeDisplayName(actorDisplayName);
            existing.UpdatedUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<AlbumGuestbookEntry> AddGuestbookEntryAsync(
        string albumId,
        string authorId,
        string authorDisplayName,
        string text,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(albumId);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorId);
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("A guestbook note is required.", nameof(text));
        if (text.Length > GuestbookMaximumLength)
            throw new ArgumentException($"Guestbook notes cannot exceed {GuestbookMaximumLength} characters.", nameof(text));

        var entry = new AlbumGuestbookEntry
        {
            AlbumId = albumId,
            AuthorId = authorId,
            AuthorDisplayName = GetSafeDisplayName(authorDisplayName),
            Text = text.Trim(),
            CreatedUtc = DateTime.UtcNow
        };

        await using var db = contextFactory.CreateDbContext();
        db.Set<AlbumGuestbookEntry>().Add(entry);
        await db.SaveChangesAsync(ct);
        return entry;
    }

    public async Task<IReadOnlyList<AlbumGuestbookEntry>> ListGuestbookEntriesAsync(
        string albumId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(albumId);
        await using var db = contextFactory.CreateDbContext();
        var entries = await db.Set<AlbumGuestbookEntry>().AsNoTracking()
            .Where(entry => entry.AlbumId == albumId)
            .ToListAsync(ct);
        return entries.OrderBy(entry => entry.CreatedUtc).ToList();
    }

    private static string GetSafeDisplayName(string? displayName) =>
        string.IsNullOrWhiteSpace(displayName) || displayName.Contains('@')
            ? "PhotoIt member"
            : displayName.Trim();
}
