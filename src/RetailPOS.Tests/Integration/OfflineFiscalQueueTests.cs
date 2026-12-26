using RetailPOS.Infrastructure.Compliance;

namespace RetailPOS.Tests.Integration;

public sealed class OfflineFiscalQueueTests : IDisposable
{
    private readonly string _tempDir;

    public OfflineFiscalQueueTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_fiscal_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task Queue_EnqueuesReadsAndMarksSubmittedWithSha256()
    {
        var queue = new OfflineFiscalSubmissionQueue(_tempDir);
        var id = await queue.EnqueueAsync("TAX_INVOICE", "26DEC_XONT_00001", "{\"total\":118000}");

        var pending = await queue.GetPendingAsync();
        Assert.Single(pending);
        Assert.Equal(id, pending[0].QueueId);
        Assert.Equal("26DEC_XONT_00001", pending[0].ComplianceSerial);
        Assert.Equal(64, pending[0].Sha256Hex.Length);

        await queue.MarkSubmittedAsync(id);
        Assert.Empty(await queue.GetPendingAsync());
        Assert.True(File.Exists(Path.Combine(_tempDir, "submitted", $"{id}.json")));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}
