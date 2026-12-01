namespace PhotoIt.Data;

public sealed record AlbumHomeSummary(
    int AlbumCount,
    int PhotoCount,
    long OriginalPhotoBytes,
    IReadOnlyList<RecentAlbumSummary> RecentAlbums);

public sealed record RecentAlbumSummary(
    string Id,
    string Name,
    DateTime UpdatedUtc,
    string? CoverPhotoId);
