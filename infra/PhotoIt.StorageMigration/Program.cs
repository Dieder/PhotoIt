using System.Security.Cryptography;
using Azure.Identity;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure;

internal static class Program
{
    private const string SourceAccountName = "saaiagentsworkflow";
    private const string ContainerName = "photos";
    private const string AlbumPrefix = "ALBUM-";

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 1 && args[0] is "--help" or "-h")
        {
            PrintUsage();
            return 0;
        }

        if (!TryParseArguments(args, out var destinationAccountName, out var execute))
        {
            PrintUsage();
            return 2;
        }

        if (!IsValidStorageAccountName(destinationAccountName)
            || string.Equals(SourceAccountName, destinationAccountName, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Specify a valid destination storage account different from the fixed source account.");
            return 2;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        try
        {
            var credential = new DefaultAzureCredential();
            var source = CreateContainer(SourceAccountName, credential);
            var destination = CreateContainer(destinationAccountName, credential);

            var sourceInventory = await ReadInventoryAsync(source, cancellation.Token);
            var destinationInventory = await ReadInventoryAsync(destination, cancellation.Token);
            await ValidateDestinationAsync(sourceInventory, destinationInventory, source, destination, cancellation.Token);

            var alreadyPresent = destinationInventory.Count;
            var toCopy = sourceInventory.Count - alreadyPresent;
            Console.WriteLine(execute ? "Mode: EXECUTE" : "Mode: DRY RUN (no blobs will be written)");
            Console.WriteLine($"Container: {ContainerName}");
            Console.WriteLine($"Exact ALBUM-* source blob count: {sourceInventory.Count}");
            Console.WriteLine($"Matching destination blob count: {alreadyPresent}");
            Console.WriteLine($"Blobs to copy: {toCopy}");

            if (!execute)
            {
                Console.WriteLine("Dry run complete. Add --execute to copy; source blobs are never changed or deleted.");
                return 0;
            }

            var copied = 0;
            foreach (var (name, snapshot) in sourceInventory)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (destinationInventory.ContainsKey(name))
                    continue;

                await CopyBlobAsync(source, destination, snapshot, cancellation.Token);
                copied++;
            }

            var sourceAfter = await ReadInventoryAsync(source, cancellation.Token);
            var destinationAfter = await ReadInventoryAsync(destination, cancellation.Token);
            await VerifyInventoriesAsync(sourceInventory, sourceAfter, destinationAfter, source, destination, cancellation.Token);

            Console.WriteLine($"Copied blobs: {copied}");
            Console.WriteLine($"Already-present matching blobs: {alreadyPresent}");
            Console.WriteLine($"Verified destination count: {destinationAfter.Count}");
            Console.WriteLine("Verification passed: exact names, sizes, headers, metadata, tags, and content hashes where available.");
            Console.WriteLine("The source was read only; no source blob was modified or deleted.");
            return 0;
        }
        catch (RequestFailedException exception)
        {
            Console.Error.WriteLine($"Storage operation failed (HTTP {exception.Status}, {exception.ErrorCode ?? "unknown"}). No per-blob names or credential material were emitted.");
            return 1;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Migration cancelled. Any completed destination copies remain; source blobs were not changed or deleted.");
            return 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Migration failed ({exception.GetType().Name}). No per-blob names or credential material were emitted.");
            return 1;
        }
    }

    private static bool TryParseArguments(string[] args, out string destinationAccountName, out bool execute)
    {
        destinationAccountName = string.Empty;
        execute = false;
        var destinationSeen = false;

        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] == "--execute" && !execute)
            {
                execute = true;
                continue;
            }

            if (args[index] == "--destination-account" && !destinationSeen && index + 1 < args.Length)
            {
                destinationAccountName = args[++index];
                destinationSeen = true;
                continue;
            }

            return false;
        }

        return destinationSeen;
    }

    private static bool IsValidStorageAccountName(string name) =>
        name.Length is >= 3 and <= 24
        && name.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9');

    private static BlobContainerClient CreateContainer(string accountName, Azure.Core.TokenCredential credential)
    {
        var service = new BlobServiceClient(new Uri($"https://{accountName}.blob.core.windows.net/"), credential);
        return service.GetBlobContainerClient(ContainerName);
    }

    private static async Task<Dictionary<string, BlobSnapshot>> ReadInventoryAsync(
        BlobContainerClient container,
        CancellationToken cancellationToken)
    {
        var inventory = new Dictionary<string, BlobSnapshot>(StringComparer.Ordinal);
        await foreach (var item in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, AlbumPrefix, cancellationToken))
        {
            if (!item.Name.StartsWith(AlbumPrefix, StringComparison.Ordinal))
                continue;

            var blob = container.GetBlobClient(item.Name);
            inventory.Add(item.Name, await BlobSnapshot.ReadAsync(blob, cancellationToken));
        }

        return inventory;
    }

    private static async Task ValidateDestinationAsync(
        IReadOnlyDictionary<string, BlobSnapshot> source,
        IReadOnlyDictionary<string, BlobSnapshot> destination,
        BlobContainerClient sourceContainer,
        BlobContainerClient destinationContainer,
        CancellationToken cancellationToken)
    {
        var extraDestinationBlobs = destination.Keys.Any(name => !source.ContainsKey(name));
        if (extraDestinationBlobs)
            throw new InvalidOperationException("The destination already contains ALBUM-* blobs not present at the source; refusing to alter or ignore destination data.");

        foreach (var (name, target) in destination)
        {
            if (!await ContentAndPropertiesMatchAsync(source[name], target, sourceContainer, destinationContainer, cancellationToken))
                throw new InvalidOperationException("A destination blob conflicts with its source counterpart; no conflicting blob was overwritten.");
        }
    }

    private static async Task CopyBlobAsync(
        BlobContainerClient source,
        BlobContainerClient destination,
        BlobSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var sourceBlob = source.GetBlobClient(snapshot.Name);
        var destinationBlob = destination.GetBlobClient(snapshot.Name);
        var download = await sourceBlob.DownloadStreamingAsync(cancellationToken: cancellationToken);
        await using var content = download.Value.Content;

        await destinationBlob.UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = snapshot.CreateHttpHeaders(),
            Metadata = snapshot.Metadata.Count == 0 ? null : new Dictionary<string, string>(snapshot.Metadata, StringComparer.OrdinalIgnoreCase),
            Tags = snapshot.Tags.Count == 0 ? null : new Dictionary<string, string>(snapshot.Tags, StringComparer.Ordinal),
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }
        }, cancellationToken);
    }

    private static async Task VerifyInventoriesAsync(
        IReadOnlyDictionary<string, BlobSnapshot> sourceBefore,
        IReadOnlyDictionary<string, BlobSnapshot> sourceAfter,
        IReadOnlyDictionary<string, BlobSnapshot> destinationAfter,
        BlobContainerClient source,
        BlobContainerClient destination,
        CancellationToken cancellationToken)
    {
        if (sourceBefore.Count != sourceAfter.Count || sourceBefore.Count != destinationAfter.Count)
            throw new InvalidOperationException("Source or destination count changed during verification.");

        foreach (var (name, original) in sourceBefore)
        {
            if (!sourceAfter.TryGetValue(name, out var currentSource)
                || !destinationAfter.TryGetValue(name, out var copied))
                throw new InvalidOperationException("A source or destination blob name changed during verification.");

            if (!await ContentAndPropertiesMatchAsync(original, currentSource, source, source, cancellationToken)
                || !await ContentAndPropertiesMatchAsync(original, copied, source, destination, cancellationToken))
                throw new InvalidOperationException("Blob verification failed; no source data was changed or deleted.");
        }
    }

    private static bool StaticPropertiesMatch(BlobSnapshot left, BlobSnapshot right) =>
        left.ContentLength == right.ContentLength
        && string.Equals(left.ContentType, right.ContentType, StringComparison.Ordinal)
        && string.Equals(left.ContentEncoding, right.ContentEncoding, StringComparison.Ordinal)
        && string.Equals(left.ContentLanguage, right.ContentLanguage, StringComparison.Ordinal)
        && string.Equals(left.ContentDisposition, right.ContentDisposition, StringComparison.Ordinal)
        && string.Equals(left.CacheControl, right.CacheControl, StringComparison.Ordinal)
        && DictionariesMatch(left.Metadata, right.Metadata, StringComparer.OrdinalIgnoreCase)
        && DictionariesMatch(left.Tags, right.Tags, StringComparer.Ordinal);

    private static async Task<bool> ContentAndPropertiesMatchAsync(
        BlobSnapshot left,
        BlobSnapshot right,
        BlobContainerClient leftContainer,
        BlobContainerClient rightContainer,
        CancellationToken cancellationToken)
    {
        if (!StaticPropertiesMatch(left, right))
            return false;

        if (left.ContentHash is not null && right.ContentHash is not null)
            return left.ContentHash.AsSpan().SequenceEqual(right.ContentHash);

        var leftHash = await ComputeSha256Async(leftContainer.GetBlobClient(left.Name), cancellationToken);
        var rightHash = await ComputeSha256Async(rightContainer.GetBlobClient(right.Name), cancellationToken);
        return CryptographicOperations.FixedTimeEquals(leftHash, rightHash);
    }

    private static async Task<byte[]> ComputeSha256Async(BlobClient blob, CancellationToken cancellationToken)
    {
        var download = await blob.DownloadStreamingAsync(cancellationToken: cancellationToken);
        await using var content = download.Value.Content;
        return await SHA256.HashDataAsync(content, cancellationToken);
    }

    private static bool DictionariesMatch(
        IReadOnlyDictionary<string, string> left,
        IReadOnlyDictionary<string, string> right,
        StringComparer keyComparer)
    {
        if (left.Count != right.Count)
            return false;

        foreach (var (key, value) in left)
        {
            var match = right.FirstOrDefault(entry => keyComparer.Equals(entry.Key, key));
            if (match.Key is null || !string.Equals(value, match.Value, StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private static void PrintUsage() =>
        Console.WriteLine("Usage: dotnet run --project infra\\PhotoIt.StorageMigration -- --destination-account <name> [--execute]\nDefault mode is dry-run. Source is fixed to saaiagentsworkflow/photos; only exact ALBUM-* names are considered.");

    private sealed record BlobSnapshot(
        string Name,
        long ContentLength,
        string? ContentType,
        string? ContentEncoding,
        string? ContentLanguage,
        string? ContentDisposition,
        string? CacheControl,
        byte[]? ContentHash,
        IReadOnlyDictionary<string, string> Metadata,
        IReadOnlyDictionary<string, string> Tags)
    {
        public static async Task<BlobSnapshot> ReadAsync(BlobClient blob, CancellationToken cancellationToken)
        {
            var properties = (await blob.GetPropertiesAsync(cancellationToken: cancellationToken)).Value;
            var tags = (await blob.GetTagsAsync(cancellationToken: cancellationToken)).Value.Tags;
            return new BlobSnapshot(
                blob.Name,
                properties.ContentLength,
                properties.ContentType,
                properties.ContentEncoding,
                properties.ContentLanguage,
                properties.ContentDisposition,
                properties.CacheControl,
                properties.ContentHash,
                new Dictionary<string, string>(properties.Metadata ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, string>(tags ?? new Dictionary<string, string>(), StringComparer.Ordinal));
        }

        public BlobHttpHeaders CreateHttpHeaders() => new()
        {
            ContentType = ContentType,
            ContentEncoding = ContentEncoding,
            ContentLanguage = ContentLanguage,
            ContentDisposition = ContentDisposition,
            CacheControl = CacheControl,
            ContentHash = ContentHash
        };
    }
}
