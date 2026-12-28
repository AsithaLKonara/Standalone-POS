using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RetailPOS.Infrastructure.Compliance;

public sealed record FiscalSubmissionItem(
    string QueueId,
    string DocumentType,
    string ComplianceSerial,
    string PayloadJson,
    string Sha256Hex,
    DateTime QueuedAtUtc);

public interface IFiscalSubmissionClient
{
    Task<string> EnqueueAsync(string documentType, string complianceSerial, string payloadJson, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FiscalSubmissionItem>> GetPendingAsync(CancellationToken cancellationToken = default);
    Task MarkSubmittedAsync(string queueId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Offline-first fiscal/RAMIS submission queue. Stores signed compliance bundles locally
/// under ProgramData\XONIT\RetailPOS\FiscalQueue\pending\ until connectivity/API transport is enabled.
/// </summary>
public sealed class OfflineFiscalSubmissionQueue : IFiscalSubmissionClient
{
    private readonly string _pendingDir;
    private readonly string _submittedDir;
    private readonly string _corruptDir;

    public OfflineFiscalSubmissionQueue(string rootQueueDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootQueueDirectory);
        _pendingDir = Path.GetFullPath(Path.Combine(rootQueueDirectory, "pending"));
        _submittedDir = Path.GetFullPath(Path.Combine(rootQueueDirectory, "submitted"));
        _corruptDir = Path.GetFullPath(Path.Combine(rootQueueDirectory, "corrupt"));
        Directory.CreateDirectory(_pendingDir);
        Directory.CreateDirectory(_submittedDir);
        Directory.CreateDirectory(_corruptDir);
    }

    public async Task<string> EnqueueAsync(string documentType, string complianceSerial, string payloadJson, CancellationToken cancellationToken = default)
    {
        var queueId = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid().ToString("N")[..8]}";
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();
        var item = new FiscalSubmissionItem(queueId, documentType, complianceSerial, payloadJson, sha, DateTime.UtcNow);
        var finalPath = Path.Combine(_pendingDir, $"{queueId}.json");
        var tmpPath = Path.Combine(_pendingDir, $"{queueId}.{Guid.NewGuid():N}.tmp");
        var json = JsonSerializer.Serialize(item, new JsonSerializerOptions { WriteIndented = true });

        try
        {
            await File.WriteAllTextAsync(tmpPath, json, cancellationToken).ConfigureAwait(false);
            File.Move(tmpPath, finalPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tmpPath))
                    File.Delete(tmpPath);
            }
            catch
            {
                // Best-effort cleanup of temp file
            }
            throw;
        }

        return queueId;
    }

    public async Task<IReadOnlyList<FiscalSubmissionItem>> GetPendingAsync(CancellationToken cancellationToken = default)
    {
        var list = new List<FiscalSubmissionItem>();
        foreach (var file in Directory.EnumerateFiles(_pendingDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var json = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                var item = JsonSerializer.Deserialize<FiscalSubmissionItem>(json);
                if (item is null)
                {
                    MoveToCorrupt(file);
                    continue;
                }
                list.Add(item);
            }
            catch (Exception ex) when (ex is JsonException or IOException or FormatException or NotSupportedException)
            {
                MoveToCorrupt(file);
            }
        }
        return list;
    }

    public Task MarkSubmittedAsync(string queueId, CancellationToken cancellationToken = default)
    {
        var (src, dst) = ValidateAndResolveQueuePaths(queueId);
        if (File.Exists(src))
            File.Move(src, dst, overwrite: true);
        return Task.CompletedTask;
    }

    private (string PendingPath, string SubmittedPath) ValidateAndResolveQueuePaths(string queueId)
    {
        if (string.IsNullOrWhiteSpace(queueId)
            || queueId.Contains("..", StringComparison.Ordinal)
            || queueId.Contains('/', StringComparison.Ordinal)
            || queueId.Contains('\\', StringComparison.Ordinal)
            || Path.IsPathRooted(queueId)
            || queueId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Invalid queue identifier.", nameof(queueId));
        }

        var fileName = $"{queueId}.json";
        var src = Path.GetFullPath(Path.Combine(_pendingDir, fileName));
        var dst = Path.GetFullPath(Path.Combine(_submittedDir, fileName));

        if (!IsDirectChildOf(_pendingDir, src) || !IsDirectChildOf(_submittedDir, dst))
            throw new ArgumentException("Queue identifier resolves outside the queue directory.", nameof(queueId));

        return (src, dst);
    }

    private static bool IsDirectChildOf(string parentDir, string resolvedFilePath)
    {
        var prefix = parentDir.EndsWith(Path.DirectorySeparatorChar)
            ? parentDir
            : parentDir + Path.DirectorySeparatorChar;
        return resolvedFilePath.StartsWith(prefix, StringComparison.Ordinal)
            && string.Equals(Path.GetDirectoryName(resolvedFilePath), parentDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.Ordinal);
    }

    private void MoveToCorrupt(string pendingFilePath)
    {
        try
        {
            Directory.CreateDirectory(_corruptDir);
            if (File.Exists(pendingFilePath))
            {
                var dst = Path.Combine(_corruptDir, Path.GetFileName(pendingFilePath));
                File.Move(pendingFilePath, dst, overwrite: true);
            }
        }
        catch
        {
            // Ignore quarantine errors so remaining pending items can still be processed
        }
    }
}
