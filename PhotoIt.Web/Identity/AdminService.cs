using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PhotoIt.Data;
using PhotoIt.Web.Data;

namespace PhotoIt.Web.Identity;

public sealed record AdminUserSummary(
    string Id,
    string? UserName,
    string? Email,
    DateTime RegisteredUtc,
    DateTimeOffset? LockoutEnd,
    bool EmailConfirmed,
    bool IsLocked,
    IReadOnlyList<AdminUserAlbumSummary> Albums,
    bool IsCurrentUser);

public sealed record AdminUserAlbumSummary(string Id, string Title, int PhotoCount);

public sealed record AdminAlbumSummary(
    string Id,
    string Title,
    string OwnerId,
    string? OwnerName,
    string? OwnerEmail,
    DateTime CreatedUtc,
    int PhotoCount,
    bool IsHidden,
    int ViewCount,
    DateTime? LastViewedUtc);

public sealed class AdminService(
    UserManager<ApplicationUser> userManager,
    AlbumCatalog albumCatalog,
    AlbumWebContext context,
    ILogger<AdminService> logger,
    AuthenticationStateProvider authenticationStateProvider)
{
    public async Task<IReadOnlyList<AdminUserSummary>> ListUsersAsync(CancellationToken ct = default)
    {
        var principal = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;
        var users = await userManager.Users.AsNoTracking()
            .OrderBy(user => user.UserName)
            .ToListAsync(ct);
        var albums = await albumCatalog.ListAllAsync(ct);
        var photoCounts = await context.AlbumPhotos.AsNoTracking()
            .Select(photo => photo.AlbumId)
            .ToListAsync(ct);
        var countsByAlbum = photoCounts
            .GroupBy(albumId => albumId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        var now = DateTimeOffset.UtcNow;
        return users.Select(user =>
        {
            var ownedAlbums = albums
                .Where(album => string.Equals(album.UserId, user.Id, StringComparison.OrdinalIgnoreCase))
                .Select(album => new AdminUserAlbumSummary(
                    album.Id,
                    album.Name,
                    countsByAlbum.GetValueOrDefault(album.Id)))
                .ToList();
            var lockoutEnd = user.LockoutEnd;
            return new AdminUserSummary(
                user.Id,
                user.UserName,
                user.Email,
                user.RegisteredUtc,
                lockoutEnd,
                user.EmailConfirmed,
                lockoutEnd.HasValue && lockoutEnd.Value > now,
                ownedAlbums,
                IsCurrentUser(principal, user.Id));
        }).ToList();
    }

    public async Task<IReadOnlyList<AdminAlbumSummary>> ListAlbumsAsync(CancellationToken ct = default)
    {
        var albums = await albumCatalog.ListAllAsync(ct);
        var albumIds = albums.Select(album => album.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var photoCounts = await context.AlbumPhotos.AsNoTracking()
            .Where(photo => albumIds.Contains(photo.AlbumId))
            .Select(photo => photo.AlbumId)
            .ToListAsync(ct);
        var countsByAlbum = photoCounts
            .GroupBy(albumId => albumId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        var ownerIds = albums.Select(album => album.UserId)
            .Where(userId => !string.IsNullOrWhiteSpace(userId))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var owners = await userManager.Users.AsNoTracking()
            .Where(user => ownerIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user, StringComparer.OrdinalIgnoreCase, ct);

        return albums.Select(album =>
        {
            owners.TryGetValue(album.UserId, out var owner);
            return new AdminAlbumSummary(
                album.Id,
                album.Name,
                album.UserId,
                owner?.UserName,
                owner?.Email,
                album.CreatedUtc,
                countsByAlbum.GetValueOrDefault(album.Id),
                album.IsHidden,
                album.ViewCount,
                album.LastViewedUtc);
        }).ToList();
    }

    public async Task<IdentityResult> LockUserAsync(string userId)
    {
        var principal = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;
        if (principal.Identity?.IsAuthenticated != true ||
            !principal.IsInRole("Administrator") ||
            string.IsNullOrWhiteSpace(userManager.GetUserId(principal)))
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = "Unauthorized",
                Description = "An authenticated administrator account is required."
            });
        }

        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return IdentityResult.Failed(new IdentityError { Description = "User not found." });

        if (IsCurrentUser(principal, user.Id))
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = "SelfLockout",
                Description = "You cannot lock your own account."
            });
        }

        var enableResult = await userManager.SetLockoutEnabledAsync(user, true);
        if (!enableResult.Succeeded)
            return enableResult;
        var lockoutResult = await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
        if (lockoutResult.Succeeded)
            logger.LogWarning("Administrator locked user account {UserId}", userId);
        return lockoutResult;
    }

    public async Task<IdentityResult> UnlockUserAsync(string userId)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return IdentityResult.Failed(new IdentityError { Description = "User not found." });

        var result = await userManager.SetLockoutEndDateAsync(user, null);
        if (result.Succeeded)
            logger.LogWarning("Administrator unlocked user account {UserId}", userId);
        return result;
    }

    public async Task<IdentityResult> ConfirmUserAsync(string userId)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return IdentityResult.Failed(new IdentityError { Description = "User not found." });

        user.EmailConfirmed = true;
        var result = await userManager.UpdateAsync(user);
        if (result.Succeeded)
            logger.LogWarning("Administrator confirmed user account {UserId}", userId);
        return result;
    }

    public async Task<bool> SetAlbumHiddenAsync(string albumId, bool isHidden)
    {
        var changed = await albumCatalog.SetHiddenAsync(albumId, isHidden);
        if (changed)
            logger.LogWarning(
                "Administrator {Action} album {AlbumId}",
                isHidden ? "hid" : "restored",
                albumId);
        return changed;
    }

    private bool IsCurrentUser(ClaimsPrincipal principal, string userId) =>
        principal.Identity?.IsAuthenticated == true &&
        string.Equals(userManager.GetUserId(principal), userId, StringComparison.Ordinal);
}
