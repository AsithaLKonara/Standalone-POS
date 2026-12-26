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

    public OfflineFiscalSubmissionQueue(string rootQueueDirectory)
    {
        _pendingDir = Path.Combine(rootQueueDirectory, "pending");
        _submittedDir = Path.Combine(rootQueueDirectory, "submitted");
        Directory.CreateDirectory(_pendingDir);
        Directory.CreateDirectory(_submittedDir);
    }

    public async Task<string> EnqueueAsync(string documentType, string complianceSerial, string payloadJson, CancellationToken cancellationToken = default)
    {
        var queueId = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid().ToString("N")[..8]}";
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();
        var item = new FiscalSubmissionItem(queueId, documentType, complianceSerial, payloadJson, sha, DateTime.UtcNow);
        var path = Path.Combine(_pendingDir, $"{queueId}.json");
        var json = JsonSerializer.Serialize(item, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
        return queueId;
    }

    public async Task<IReadOnlyList<FiscalSubmissionItem>> GetPendingAsync(CancellationToken cancellationToken = default)
    {
        var list = new List<FiscalSubmissionItem>();
        foreach (var file in Directory.EnumerateFiles(_pendingDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            var json = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
            var item = JsonSerializer.Deserialize<FiscalSubmissionItem>(json);
            if (item is not null) list.Add(item);
        }
        return list;
    }

    public Task MarkSubmittedAsync(string queueId, CancellationToken cancellationToken = default)
    {
        var src = Path.Combine(_pendingDir, $"{queueId}.json");
        var dst = Path.Combine(_submittedDir, $"{queueId}.json");
        if (File.Exists(src))
            File.Move(src, dst, overwrite: true);
        return Task.CompletedTask;
    }
}
