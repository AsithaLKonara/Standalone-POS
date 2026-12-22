using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Tests.Unit;

public sealed class HardwareAdaptersTests
{
    [Theory]
    [InlineData("ST,GS,+  1.250 kg", 3, 1.250)]
    [InlineData("US,NT, 0.750kg", 3, 0.750)]
    [InlineData("2.4567", 2, 2.46)]
    [InlineData("0.000", 3, 0.000)]
    public void ScaleProtocolParser_ParsesCommonSerialFormats(string raw, int decimals, decimal expected)
    {
        Assert.True(ScaleProtocolParser.TryParseWeight(raw, decimals, out var actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void PoleDisplayFormatter_ProducesExact40CharVfdFrame()
    {
        var frame = PoleDisplayFormatter.FormatTotalFrame(1250.50m);
        Assert.Equal(40, frame.Length);
        Assert.StartsWith("TOTAL", frame);
        Assert.Contains("Rs. 1,250.50", frame);
    }

    [Fact]
    public async Task EscPosReceiptPrinter_WritesValidReceiptBytesToTarget()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"xonit_receipt_{Guid.NewGuid():N}.bin");
        try
        {
            var printer = new EscPosReceiptPrinter(tempFile);
            Assert.True(await printer.TestConnectionAsync());

            await printer.PrintReceiptAsync(new Receipt
            {
                StoreName = "XONIT Test",
                ReceiptNumber = "TERM-01-00001",
                CashierName = "Admin",
                SaleTimeLocal = DateTime.Now,
                PaperWidth = PaperWidth.Mm80,
                TotalMinor = Money.ToMinorUnits(500m),
                SubtotalMinor = Money.ToMinorUnits(500m),
                PaidMinor = Money.ToMinorUnits(500m)
            });

            var bytes = await File.ReadAllBytesAsync(tempFile);
            Assert.True(bytes.Length > 20);
            Assert.Equal(0x1B, bytes[0]);
            Assert.Equal(0x40, bytes[1]);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
