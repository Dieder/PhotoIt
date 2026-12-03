using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

namespace PhotoIt.Data;

public sealed class AlbumCatalog
{
    private readonly IPhotoItContextFactory _contextFactory;

    public AlbumCatalog(IPhotoItContextFactory contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public async Task<IReadOnlyList<Album>> ListAsync(CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        return await db.Set<Album>().AsNoTracking()
            .Where(album => !album.IsHidden)
            .OrderByDescending(album => album.UpdatedUtc)
            .ToListAsync(ct);
    }

    public async Task<AlbumHomeSummary> GetHomeSummaryAsync(
        string ownerId,
        int recentAlbumLimit = 6,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(recentAlbumLimit);

        await using var db = _contextFactory.CreateDbContext();
        var albums = await db.Set<Album>().AsNoTracking()
            .Where(album => album.UserId == ownerId && !album.IsHidden)
            .OrderByDescending(album => album.UpdatedUtc)
            .Select(album => new HomeAlbumProjection(
                album.Id,
                album.Name,
                album.UpdatedUtc))
            .ToListAsync(ct);

        if (albums.Count == 0)
            return new AlbumHomeSummary(0, 0, 0, []);

        var albumIds = albums.Select(album => album.Id).ToArray();
        var photos = await db.Set<AlbumPhoto>().AsNoTracking()
            .Where(photo => photo.UserId == ownerId && albumIds.Contains(photo.AlbumId))
            .Select(photo => new AlbumPhoto
            {
                Id = photo.Id,
                AlbumId = photo.AlbumId,
                UserId = photo.UserId,
                OriginalFileName = photo.OriginalFileName,
                ContentType = photo.ContentType,
                Length = photo.Length,
                IsPendingEdit = photo.IsPendingEdit
            })
            .ToListAsync(ct);

        var originalPhotos = photos
            .Where(photo => !photo.IsPendingEdit && !PhotoType.IsVideo(photo))
            .ToArray();
        var recentAlbums = albums.Take(recentAlbumLimit).ToArray();
        var recentAlbumIds = recentAlbums.Select(album => album.Id).ToArray();
        var layouts = await db.Set<ViewableAlbumLayout>().AsNoTracking()
            .Where(layout => recentAlbumIds.Contains(layout.AlbumId))
            .Select(layout => new { layout.AlbumId, layout.CoverPhotoId })
            .ToListAsync(ct);
        var photoIdsByAlbum = originalPhotos
            .GroupBy(photo => photo.AlbumId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(photo => photo.Id).ToHashSet(StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);
        var coverPhotoIds = layouts
            .Where(layout => !string.IsNullOrWhiteSpace(layout.CoverPhotoId)
                && photoIdsByAlbum.TryGetValue(layout.AlbumId, out var photoIds)
                && photoIds.Contains(layout.CoverPhotoId))
            .ToDictionary(
                layout => layout.AlbumId,
                layout => layout.CoverPhotoId!,
                StringComparer.OrdinalIgnoreCase);

        return new AlbumHomeSummary(
            albums.Count,
            originalPhotos.Length,
            originalPhotos.Sum(photo => Math.Max(0, photo.Length)),
            recentAlbums.Select(album => new RecentAlbumSummary(
                album.Id,
                album.Name,
                album.UpdatedUtc,
                coverPhotoIds.GetValueOrDefault(album.Id))).ToArray());
    }

    public async Task<IReadOnlyList<Album>> ListAllAsync(CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        return await db.Set<Album>().AsNoTracking()
            .OrderByDescending(album => album.UpdatedUtc)
            .ToListAsync(ct);
    }

    public async Task<Album?> GetAsync(string id, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        return await db.Set<Album>().AsNoTracking().FirstOrDefaultAsync(album => album.Id == id, ct);
    }

    public async Task<Album?> GetOwnedAsync(string ownerId, string albumId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(albumId);
        await using var db = _contextFactory.CreateDbContext();
        return await db.Set<Album>().AsNoTracking()
            .FirstOrDefaultAsync(album => album.UserId == ownerId && album.Id == albumId, ct);
    }

    public async Task<string[]> PhotoIdsAsync(string albumId, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        return await db.Set<AlbumPhoto>().AsNoTracking()
            .Where(photo => photo.AlbumId == albumId)
            .Select(photo => photo.Id)
            .ToArrayAsync(ct);
    }

    public async Task<Album?> GetSharedAsync(string slug, int seed, CancellationToken ct = default)
    {
        var normalizedSlug = NormalizeShareSlug(slug);
        if (string.IsNullOrWhiteSpace(normalizedSlug) || seed <= 0)
            return null;

        await using var db = _contextFactory.CreateDbContext();
        return await db.Set<Album>().AsNoTracking()
            .FirstOrDefaultAsync(album =>
                !album.IsHidden &&
                album.ShareSlug == normalizedSlug &&
                album.ShareSeed == seed, ct);
    }

    public async Task<bool> RecordSharedLinkViewAsync(string albumId, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        var album = await db.Set<Album>().FirstOrDefaultAsync(album => album.Id == albumId, ct);
        if (album is null || album.IsHidden)
            return false;

        album.ViewCount++;
        album.LastViewedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> SetHiddenAsync(string albumId, bool isHidden, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        var album = await db.Set<Album>().FirstOrDefaultAsync(album => album.Id == albumId, ct);
        if (album is null)
            return false;

        album.IsHidden = isHidden;
        album.UpdatedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task EnsureShareLinkAsync(Album album, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(album);

        var slug = FormatShareSlug(album.UserId);
        if (string.Equals(album.ShareSlug, slug, StringComparison.Ordinal) && album.ShareSeed > 0)
            return;

        album.ShareSlug = slug;
        await using var db = _contextFactory.CreateDbContext();
        album.ShareSeed = RandomNumberGenerator.GetInt32(1, int.MaxValue);

        db.Set<Album>().Update(album);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> ImageFolderNameExistsAsync(string imageFolderName, CancellationToken ct = default)
    {
        var normalizedName = NormalizeFolderName(imageFolderName);
        await using var db = _contextFactory.CreateDbContext();
        return await db.Set<Album>()
            .FirstOrDefaultAsync(album => album.ImageFolderName == normalizedName, ct) is not null;
    }

    public async Task CreateAsync(Album album, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(album);
        if (!Enum.IsDefined(album.DefaultPageTransition))
            throw new ArgumentException("Invalid album page transition.", nameof(album));
        album.Id = Guid.NewGuid().ToString("N");
        album.CreatedUtc = DateTime.UtcNow;
        album.UpdatedUtc = album.CreatedUtc;
        album.ImageFolderName = $"ALBUM-{album.Id.ToUpperInvariant()}";
        await using var db = _contextFactory.CreateDbContext();
        db.Set<Album>().Add(album);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> UpdateAsync(Album album, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(album);
        if (!Enum.IsDefined(album.DefaultPageTransition))
            throw new ArgumentException("Invalid album page transition.", nameof(album));
        album.ImageFolderName = NormalizeFolderName(album.ImageFolderName);
        album.UpdatedUtc = DateTime.UtcNow;
        await using var db = _contextFactory.CreateDbContext();
        var existing = await db.Set<Album>()
            .Where(existing => existing.UserId == album.UserId)
            .FirstOrDefaultAsync(existing => existing.Id == album.Id, ct);
        if (existing is null)
            return false;

        var layout = await db.Set<ViewableAlbumLayout>().AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.AlbumId == album.Id, ct);
        if (layout is not null)
        {
            var albumPhotoIds = await db.Set<AlbumPhoto>().AsNoTracking()
                .Where(photo => photo.AlbumId == album.Id)
                .Select(photo => photo.Id)
                .ToListAsync(ct);
            AlbumChapterPageRules.Validate(
                album,
                layout.Pages,
                albumPhotoIds.ToHashSet(StringComparer.OrdinalIgnoreCase),
                layout.Pages.Count(page => string.IsNullOrWhiteSpace(page.ChapterId)));
        }

        AlbumGraphUpdater.CopyInto(existing, album);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        var album = await db.Set<Album>().FirstOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (album is null)
            return false;

        var photos = await db.Set<AlbumPhoto>().Where(photo => photo.AlbumId == id).ToListAsync(ct);
        var layout = await db.Set<ViewableAlbumLayout>().FirstOrDefaultAsync(layout => layout.AlbumId == id, ct);
        db.RemoveRange(photos);
        if (layout is not null)
            db.Remove(layout);
        db.Remove(album);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<AlbumPhoto>> ListPhotosAsync(string albumId, CancellationToken ct = default)
    {
        var photos = await ListAllPhotosAsync(albumId, ct);
        return photos.Where(photo => !photo.IsPendingEdit).ToList();
    }

    public async Task<IReadOnlyList<AlbumPhoto>> ListPendingEditsAsync(string albumId, string? sourcePhotoId = null, CancellationToken ct = default)
    {
        var photos = await ListAllPhotosAsync(albumId, ct);
        return photos
            .Where(photo => photo.IsPendingEdit
                && (sourcePhotoId is null
                    || string.Equals(photo.EditSourcePhotoId, sourcePhotoId, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    /// <summary>
    /// Accepts a pending edit. When a slot is given, only that slot is switched from the original photo to the result;
    /// otherwise the result simply becomes a normal album photo.
    /// </summary>
    public async Task<bool> AcceptEditAsync(
        string albumId,
        string pendingPhotoId,
        int? pageNumber = null,
        int? slotIndex = null,
        CancellationToken ct = default)
    {
        var pending = await GetPhotoAsync(albumId, pendingPhotoId, ct);
        if (pending is null || !pending.IsPendingEdit || string.IsNullOrWhiteSpace(pending.EditSourcePhotoId))
            return false;

        if (pageNumber is not null && slotIndex is not null)
        {
            var album = await GetAsync(albumId, ct);
            var layout = await GetLayoutAsync(albumId, ct);
            if (album is null || layout is null
                || !PhotoEditRules.TryReplaceSlot(album, layout, pageNumber.Value, slotIndex.Value, pending.EditSourcePhotoId, pending.Id))
                return false;

            await UpdateAsync(album, ct);
            await SaveLayoutAsync(layout, ct);
        }

        pending.IsPendingEdit = false;
        return await UpdatePhotoAsync(pending, ct);
    }

    public async Task<bool> DeclineEditAsync(string albumId, string pendingPhotoId, CancellationToken ct = default)
    {
        var pending = await GetPhotoAsync(albumId, pendingPhotoId, ct);
        if (pending is null || !pending.IsPendingEdit)
            return false;

        return await DeletePhotoAsync(pending.Id, ct);
    }

    private async Task<List<AlbumPhoto>> ListAllPhotosAsync(string albumId, CancellationToken ct)
    {
        await using var db = _contextFactory.CreateDbContext();
        var photos = await db.Set<AlbumPhoto>().Where(photo => photo.AlbumId == albumId)
            .ToListAsync(ct);
        return photos.OrderByDescending(photo => photo.DateTakenUtc ?? photo.UploadedUtc).ToList();
    }

    public static DateTime GetDisplayDate(AlbumPhoto photo)
    {
        return photo.DateTakenUtc.HasValue
            ? photo.DateTakenUtc.Value.ToLocalTime()
            : photo.UploadedUtc.ToLocalTime();
    }

    public static DateTime GetDisplayDate(DateTime? dateTakenUtc, DateTime uploadedUtc)
    {
        return dateTakenUtc.HasValue
            ? dateTakenUtc.Value.ToLocalTime()
            : uploadedUtc.ToLocalTime();
    }

    public async Task AddPhotoAsync(AlbumPhoto photo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        await using var db = _contextFactory.CreateDbContext();
        db.Set<AlbumPhoto>().Add(photo);
        await db.SaveChangesAsync(ct);
    }

    public async Task<AlbumPhoto?> GetPhotoAsync(string albumId, string photoId, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        var photo = await db.Set<AlbumPhoto>().FirstOrDefaultAsync(photo =>
            photo.AlbumId == albumId && photo.Id == photoId, ct);
        return photo;
    }

    public async Task<bool> DeletePhotoAsync(string id, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        var photo = await db.Set<AlbumPhoto>().FirstOrDefaultAsync(existing => existing.Id == id, ct);
        if (photo is null || await IsPhotoReferencedAsync(id, ct))
            return false;

        db.Remove(photo);
        return await db.SaveChangesAsync(ct) > 0;
    }

    public async Task<bool> IsPhotoReferencedAsync(string photoId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(photoId);

        await using var db = _contextFactory.CreateDbContext();
        var albums = await db.Set<Album>().AsNoTracking().ToListAsync(ct);
        var layouts = await db.Set<ViewableAlbumLayout>().AsNoTracking().ToListAsync(ct);
        return AlbumPhotoReferenceChecker.IsReferenced(photoId, albums, layouts);
    }

    public async Task<bool> UpdatePhotoAsync(AlbumPhoto photo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        await using var db = _contextFactory.CreateDbContext();
        var existing = await db.Set<AlbumPhoto>()
            .Where(existing => existing.AlbumId == photo.AlbumId)
            .AsNoTracking()
            .FirstOrDefaultAsync(existing => existing.Id == photo.Id, ct);
        if (existing is null)
            return false;

        db.Set<AlbumPhoto>().Update(photo);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task TouchAsync(string albumId, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        var album = await db.Set<Album>().FirstOrDefaultAsync(album => album.Id == albumId, ct);
        if (album is null)
            return;

        album.UpdatedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<ViewableAlbumLayout?> GetLayoutAsync(string albumId, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        var layout = await db.Set<ViewableAlbumLayout>().AsNoTracking()
            .FirstOrDefaultAsync(layout => layout.AlbumId == albumId, ct);
        if (layout is not null)
            NormalizeLayout(layout);

        return layout;
    }

    public async Task<bool> HasLayoutAsync(string albumId, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        return await db.Set<ViewableAlbumLayout>()
            .Where(layout => layout.AlbumId == albumId)
            .FirstOrDefaultAsync(layout => layout.AlbumId == albumId, ct) is not null;
    }

    public async Task SaveLayoutAsync(ViewableAlbumLayout layout, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Pages.Any(page => page.Transition is { } transition && !Enum.IsDefined(transition)))
            throw new ArgumentException("Invalid page transition.", nameof(layout));
        if (string.IsNullOrWhiteSpace(layout.AlbumId))
            throw new ArgumentException("AlbumId is required.", nameof(layout));

        NormalizeLayout(layout);
        layout.UpdatedUtc = DateTime.UtcNow;
        await using var db = _contextFactory.CreateDbContext();
        var existing = await db.Set<ViewableAlbumLayout>()
            .Where(candidate => candidate.AlbumId == layout.AlbumId)
            .FirstOrDefaultAsync(candidate => candidate.AlbumId == layout.AlbumId, ct);
        var albumForValidation = await db.Set<Album>().AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == layout.AlbumId, ct);
        if (albumForValidation is null)
            throw new InvalidOperationException("The album for this layout could not be found.");

        var albumPhotoIds = await db.Set<AlbumPhoto>().AsNoTracking()
            .Where(photo => photo.AlbumId == layout.AlbumId)
            .Select(photo => photo.Id)
            .ToListAsync(ct);
        AlbumChapterPageRules.Validate(
            albumForValidation,
            layout.Pages,
            albumPhotoIds.ToHashSet(StringComparer.OrdinalIgnoreCase),
            existing?.Pages.Count(page => string.IsNullOrWhiteSpace(page.ChapterId)) ?? 0);

        var layoutToSave = existing ?? new ViewableAlbumLayout { AlbumId = layout.AlbumId };
        LayoutGraphUpdater.CopyInto(layoutToSave, layout);
        if (existing is null)
            db.Set<ViewableAlbumLayout>().Add(layoutToSave);

        var album = await db.Set<Album>().FirstOrDefaultAsync(album => album.Id == layout.AlbumId, ct);
        if (album is not null)
            album.UpdatedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> DeleteLayoutAsync(string albumId, CancellationToken ct = default)
    {
        await using var db = _contextFactory.CreateDbContext();
        var layout = await db.Set<ViewableAlbumLayout>().FirstOrDefaultAsync(layout => layout.AlbumId == albumId, ct);
        if (layout is null)
            return false;

        db.Remove(layout);
        return await db.SaveChangesAsync(ct) > 0;
    }

    private static string NormalizeFolderName(string value)
    {
        return value.Trim().ToUpperInvariant();
    }

    public async Task UpdateAlbumBackgroundAsync(string id, BackGroundFill fill, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(fill);
        await using var db = _contextFactory.CreateDbContext();
        var album = await db.Set<Album>().FirstOrDefaultAsync(album => album.Id == id, ct);
        if (album is null)
            throw new ArgumentException("Album not found.", nameof(id));
        album.BackGroundFill = fill;
        album.UpdatedUtc = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
    }

    public static string FormatShareSlug(string value)
    {
        var source = value.Trim();
        var atIndex = source.IndexOf('@');
        if (atIndex > 0)
            source = source[..atIndex];

        var builder = new System.Text.StringBuilder(source.Length);
        var separatorPending = false;
        foreach (var character in source.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character))
            {
                if (separatorPending && builder.Length > 0)
                    builder.Append('-');

                builder.Append(character);
                separatorPending = false;
            }
            else if (builder.Length > 0)
            {
                separatorPending = true;
            }
        }

        return builder.ToString().Trim('-');
    }

    private static string NormalizeShareSlug(string value)
    {
        return value.Trim().ToLowerInvariant();
    }

    private static void NormalizeLayout(ViewableAlbumLayout layout)
    {
        layout.Pages ??= [];

        foreach (var page in layout.Pages)
        {
            page.Photos ??= [];

            foreach (var slot in page.Photos)
            {
                if (slot.OffsetX is { } offsetX && !double.IsFinite(offsetX))
                    slot.OffsetX = null;

                if (slot.OffsetY is { } offsetY && !double.IsFinite(offsetY))
                    slot.OffsetY = null;

                if (!double.IsFinite(slot.PositionX))
                    slot.PositionX = 50d;
                else
                    slot.PositionX = Math.Clamp(slot.PositionX, 0d, 100d);

                if (!double.IsFinite(slot.PositionY))
                    slot.PositionY = 50d;
                else
                    slot.PositionY = Math.Clamp(slot.PositionY, 0d, 100d);

                if (!double.IsFinite(slot.Zoom))
                    slot.Zoom = 1d;
                else
                    slot.Zoom = Math.Clamp(slot.Zoom, 1d, 3d);
            }
        }

    }

    private sealed record HomeAlbumProjection(string Id, string Name, DateTime UpdatedUtc);
}
