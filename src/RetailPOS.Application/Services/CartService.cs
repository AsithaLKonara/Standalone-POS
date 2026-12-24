using System.Text.Json;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Application.Services;

public sealed class CartLine
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string UnitCode { get; set; } = "PCS";
    public bool AllowsDecimal { get; set; }
    public long UnitPriceMinor { get; set; }
    public long QuantityMilli { get; set; }
    public DiscountType DiscountType { get; set; } = DiscountType.None;
    public decimal DiscountValue { get; set; }

    public long GrossTotalMinor => Quantity.MultiplyPriceByQuantity(UnitPriceMinor, QuantityMilli);

    public long DiscountMinor => DiscountType switch
    {
        DiscountType.FixedAmount => Math.Clamp(Money.ToMinorUnits(DiscountValue), 0L, GrossTotalMinor),
        DiscountType.Percentage => Money.CalculatePercentageMinor(GrossTotalMinor, DiscountValue),
        _ => 0L
    };

    public long NetTotalMinor => Math.Max(0L, GrossTotalMinor - DiscountMinor);
}

public sealed class CartState
{
    public List<CartLine> Lines { get; set; } = new();
    public DiscountType BillDiscountType { get; set; } = DiscountType.None;
    public decimal BillDiscountValue { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
}

public sealed record CartTotals(
    long SubtotalMinor,
    long ItemDiscountTotalMinor,
    long AfterItemDiscountMinor,
    long BillDiscountMinor,
    long TotalMinor);

public sealed class CartService
{
    private CartState _state = new();

    public IReadOnlyList<CartLine> Lines => _state.Lines;
    public DiscountType BillDiscountType => _state.BillDiscountType;
    public decimal BillDiscountValue => _state.BillDiscountValue;
    public long? CustomerId => _state.CustomerId;
    public string? CustomerName => _state.CustomerName;

    public void SetCustomer(long? customerId, string? customerName)
    {
        _state.CustomerId = customerId;
        _state.CustomerName = customerId.HasValue ? customerName : null;
    }

    public void OverrideUnitPrice(long productId, long newUnitPriceMinor)
    {
        var line = _state.Lines.FirstOrDefault(l => l.ProductId == productId)
            ?? throw new EntityNotFoundException("CartLine", productId);
        if (newUnitPriceMinor < 0)
            throw new ValidationException("Unit price cannot be negative.");
        line.UnitPriceMinor = newUnitPriceMinor;
    }

    public void AddProduct(Product product, long quantityMilli = Quantity.Scale)
    {
        if (quantityMilli <= 0)
            throw new ValidationException("Quantity must be greater than zero.");

        var existing = _state.Lines.FirstOrDefault(l => l.ProductId == product.ProductId);
        if (existing is not null)
        {
            existing.QuantityMilli += quantityMilli;
            return;
        }

        _state.Lines.Add(new CartLine
        {
            ProductId = product.ProductId,
            ProductName = product.ProductName,
            Sku = product.Sku,
            UnitCode = product.UnitCode ?? "PCS",
            AllowsDecimal = product.UnitAllowsDecimal,
            UnitPriceMinor = product.SellingPriceMinor,
            QuantityMilli = quantityMilli
        });
    }

    public void UpdateQuantity(long productId, long quantityMilli)
    {
        var line = _state.Lines.FirstOrDefault(l => l.ProductId == productId)
            ?? throw new EntityNotFoundException("CartLine", productId);

        if (quantityMilli <= 0)
        {
            _state.Lines.Remove(line);
            return;
        }

        line.QuantityMilli = quantityMilli;
    }

    public void RemoveProduct(long productId) =>
        _state.Lines.RemoveAll(l => l.ProductId == productId);

    public void SetItemDiscount(long productId, DiscountType type, decimal value)
    {
        var line = _state.Lines.FirstOrDefault(l => l.ProductId == productId)
            ?? throw new EntityNotFoundException("CartLine", productId);

        if (value < 0)
            throw new ValidationException("Discount cannot be negative.");

        line.DiscountType = type;
        line.DiscountValue = type == DiscountType.None ? 0m : value;
    }

    public void SetBillDiscount(DiscountType type, decimal value)
    {
        if (value < 0)
            throw new ValidationException("Bill discount cannot be negative.");

        _state.BillDiscountType = type;
        _state.BillDiscountValue = type == DiscountType.None ? 0m : value;
    }

    public CartTotals CalculateTotals()
    {
        long subtotal = 0;
        long itemDiscountTotal = 0;
        foreach (var line in _state.Lines)
        {
            subtotal += line.GrossTotalMinor;
            itemDiscountTotal += line.DiscountMinor;
        }

        var afterItem = Math.Max(0L, subtotal - itemDiscountTotal);
        var billDiscount = _state.BillDiscountType switch
        {
            DiscountType.FixedAmount => Math.Clamp(Money.ToMinorUnits(_state.BillDiscountValue), 0L, afterItem),
            DiscountType.Percentage => Money.CalculatePercentageMinor(afterItem, _state.BillDiscountValue),
            _ => 0L
        };

        return new CartTotals(subtotal, itemDiscountTotal, afterItem, billDiscount, Math.Max(0L, afterItem - billDiscount));
    }

    public void Clear() => _state = new CartState();

    public string Serialize() => JsonSerializer.Serialize(_state);

    public void LoadFromJson(string json)
    {
        _state = JsonSerializer.Deserialize<CartState>(json) ?? new CartState();
    }
}
