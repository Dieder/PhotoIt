using PhotoIt.Data;

namespace PhotoIt.Web.Components;

public static class PhotoBusyThumbnails
{
    public static IReadOnlyList<string> Select(string albumId, IEnumerable<AlbumPhoto> photos) =>
        photos.Where(photo => photo.AlbumId == albumId
                && !string.IsNullOrWhiteSpace(photo.Id)
                && !photo.ThumbnailUnavailable
                && !string.IsNullOrWhiteSpace(photo.ThumbnailBlobName)
                && !PhotoType.IsVideo(photo))
            .Select(photo => $"/albums/{Uri.EscapeDataString(albumId)}/photos/{Uri.EscapeDataString(photo.Id)}/thumbnail")
            .Distinct(StringComparer.Ordinal)
            .Take(4)
            .ToArray();
}
