using RetailPOS.Core.DTOs;

namespace RetailPOS.Core.Interfaces;

public interface IBarcodeScanner
{
    event Action<string>? BarcodeReceived;
}

public interface IReceiptPrinter
{
    Task PrintReceiptAsync(Receipt receipt, CancellationToken cancellationToken = default);
    Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default);
}

public interface IWeighingScale
{
    Task<decimal> ReadWeightAsync(CancellationToken cancellationToken = default);
}

public interface ICustomerDisplay
{
    Task ShowItemAsync(string name, decimal price, CancellationToken cancellationToken = default);
    Task ShowTotalAsync(decimal total, CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}

public interface ICashDrawer
{
    Task OpenDrawerAsync(CancellationToken cancellationToken = default);
    Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default);
}

public sealed record BarcodeLabelRequest(
    string ProductName,
    string Sku,
    string Barcode,
    long UnitPriceMinor,
    string CurrencySymbol = "Rs.");

public interface ILabelPrinter
{
    Task PrintLabelAsync(BarcodeLabelRequest label, int copies = 1, CancellationToken cancellationToken = default);
    Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default);
}
