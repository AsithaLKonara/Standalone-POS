using System.Globalization;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

public sealed record CheckoutPaymentInput(Core.Enums.PaymentMethod Method, long AmountMinor, string? Reference = null);

public sealed record CheckoutResult(Sale Sale, Receipt Receipt, string? PrintError);

public sealed record StoreProfile(
    string StoreName = "XONIT Retail Store",
    string? Tagline = null,
    string? Address = null,
    string? Phone = null,
    string? Email = null,
    string? Website = null,
    string? RegistrationNo = null,
    string? Tin = null,
    string? LogoPath = null,
    Core.Enums.PaperWidth PaperWidth = Core.Enums.PaperWidth.Mm80,
    string FooterMessage = "Thank you for shopping with us!",
    string? ReturnPolicy = "Exchange within 7 days with original receipt.");

public sealed class CheckoutService
{
    private readonly ISalesRepository _sales;
    private readonly IReceiptPrinter? _printer;
    private readonly string _storeId;
    private readonly string _terminalId;
    private readonly string _storeName;
    private readonly StoreProfile _storeProfile;

    public CheckoutService(
        ISalesRepository sales,
        IReceiptPrinter? printer = null,
        string storeId = "STORE-01",
        string terminalId = "TERM-01",
        string storeName = "XONIT Retail Store",
        StoreProfile? storeProfile = null)
    {
        _sales = sales;
        _printer = printer;
        _storeId = storeId;
        _terminalId = terminalId;
        _storeProfile = storeProfile ?? new StoreProfile(StoreName: storeName);
        _storeName = string.IsNullOrWhiteSpace(_storeProfile.StoreName) ? storeName : _storeProfile.StoreName;
    }

    public async Task<CheckoutResult> CompleteCheckoutAsync(
        CartService cart,
        IReadOnlyList<CheckoutPaymentInput> payments,
        long cashierUserId,
        string cashierName,
        string? idempotencyKey = null,
        DateTime? localNow = null,
        long? customerId = null,
        long? cashSessionId = null,
        bool printReceipt = true,
        CancellationToken ct = default,
        long cardSurchargeMinor = 0)
    {
        if (cart.Lines.Count == 0)
            throw new ValidationException("Cart is empty.");

        if (payments.Count == 0)
            throw new ValidationException("At least one payment is required.");

        if (cardSurchargeMinor < 0)
            throw new ValidationException("Card surcharge cannot be negative.");

        var effectiveCustomerId = customerId ?? cart.CustomerId;
        if (payments.Any(p => p.Method is Core.Enums.PaymentMethod.CustomerCredit or Core.Enums.PaymentMethod.StoreCredit)
            && !effectiveCustomerId.HasValue)
        {
            throw new ValidationException("Please select a customer for Customer Credit or Store Credit payments.");
        }

        var totals = cart.CalculateTotals();
        var effectiveTotal = totals.TotalMinor + cardSurchargeMinor;
        var paidTotal = payments.Sum(p => p.AmountMinor);
        if (paidTotal < effectiveTotal)
            throw new ValidationException("Payment amount is less than total due.");

        var change = Math.Max(0L, paidTotal - effectiveTotal);
        var nowLocal = localNow ?? DateTime.Now;
        var dateLocal = nowLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var nowUtc = DateTime.UtcNow;

        var sale = new Sale
        {
            TransactionId = Guid.NewGuid().ToString("N"),
            // Allocated atomically inside CommitSaleAtomicAsync's IMMEDIATE transaction to prevent collisions.
            ReceiptNumber = string.Empty,
            StoreId = _storeId,
            TerminalId = _terminalId,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey,
            SaleDateLocal = dateLocal,
            CreatedAtUtc = nowUtc,
            CashierUserId = cashierUserId,
            CustomerId = effectiveCustomerId,
            CashSessionId = cashSessionId,
            SubtotalMinor = totals.SubtotalMinor,
            ItemDiscountTotalMinor = totals.ItemDiscountTotalMinor,
            BillDiscountType = cart.BillDiscountType,
            BillDiscountValue = cart.BillDiscountValue,
            BillDiscountMinor = totals.BillDiscountMinor,
            CardSurchargeMinor = cardSurchargeMinor,
            TotalMinor = effectiveTotal,
            PaidTotalMinor = paidTotal,
            ChangeMinor = change,
            Items = cart.Lines.Select(l => new SaleItem
            {
                ProductId = l.ProductId,
                ProductName = l.ProductName,
                Sku = l.Sku,
                UnitCode = l.UnitCode,
                QuantityMilli = l.QuantityMilli,
                UnitPriceMinor = l.UnitPriceMinor,
                DiscountType = l.DiscountType,
                DiscountValue = l.DiscountValue,
                DiscountMinor = l.DiscountMinor,
                LineTotalMinor = l.NetTotalMinor
            }).ToList(),
            Payments = payments.Select(p => new Payment
            {
                Method = p.Method,
                AmountMinor = p.AmountMinor,
                TenderedAmountMinor = p.AmountMinor,
                Reference = p.Reference,
                PaidAtUtc = nowUtc
            }).ToList()
        };

        await _sales.CommitSaleAtomicAsync(sale, nowLocal.Date, ct).ConfigureAwait(false);

        var receipt = BuildReceipt(sale, cashierName, nowLocal, isReprint: false);
        string? printError = null;

        // Rule: Printing failure MUST NEVER reverse a completed sale!
        if (printReceipt && _printer is not null)
        {
            try
            {
                await _printer.PrintReceiptAsync(receipt, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                printError = ex.Message;
            }
        }

        return new CheckoutResult(sale, receipt, printError);
    }

    public Receipt BuildReceipt(Sale sale, string cashierName, DateTime localTime, bool isReprint) => new()
    {
        StoreName = _storeName,
        StoreTagline = _storeProfile.Tagline,
        StoreAddress = _storeProfile.Address,
        StorePhone = _storeProfile.Phone,
        StoreEmail = _storeProfile.Email,
        StoreWebsite = _storeProfile.Website,
        StoreRegistrationNo = _storeProfile.RegistrationNo,
        StoreTin = _storeProfile.Tin,
        LogoPath = _storeProfile.LogoPath,
        IsTaxInvoice = !string.IsNullOrWhiteSpace(_storeProfile.Tin),
        PaperWidth = _storeProfile.PaperWidth,
        ReceiptNumber = sale.ReceiptNumber,
        TerminalId = sale.TerminalId,
        CashierName = cashierName,
        SaleTimeLocal = localTime,
        SubtotalMinor = sale.SubtotalMinor,
        TotalDiscountMinor = sale.ItemDiscountTotalMinor + sale.BillDiscountMinor,
        CardSurchargeMinor = sale.CardSurchargeMinor,
        TotalMinor = sale.TotalMinor,
        PaidMinor = sale.PaidTotalMinor,
        ChangeMinor = sale.ChangeMinor,
        Lines = sale.Items.Select(i => new ReceiptLineItem(
            i.ProductName, i.QuantityMilli, i.UnitCode, i.UnitPriceMinor, i.DiscountMinor, i.LineTotalMinor, i.Sku)).ToList(),
        Payments = sale.Payments.Select(p => new ReceiptPaymentLine(p.Method, p.AmountMinor, p.Reference)).ToList(),
        FooterMessage = string.IsNullOrWhiteSpace(_storeProfile.FooterMessage) ? "Thank you for shopping with us!" : _storeProfile.FooterMessage,
        ReturnPolicy = _storeProfile.ReturnPolicy,
        IsReprint = isReprint
    };
}
