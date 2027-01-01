using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Tests.Unit;

public sealed class BillTemplateTests
{
    [Fact]
    public void EscPosReceiptFormatter_RendersCompleteBusinessDetails_TaxInvoice_Savings_AndReturnPolicy()
    {
        var receipt = new Receipt
        {
            StoreName = "SuperMart Colombo",
            StoreTagline = "Freshness You Can Trust",
            StoreAddress = "123 Galle Road\nColombo 03",
            StorePhone = "011-2345678",
            StoreEmail = "info@supermart.lk",
            StoreWebsite = "www.supermart.lk",
            StoreRegistrationNo = "PV-998877",
            StoreTin = "123456789",
            IsTaxInvoice = true,
            TaxInvoiceSerial = "26DEC_SMRT_00042",
            ReceiptNumber = "TERM-01-20261227-00042",
            TerminalId = "TERM-01",
            CashierName = "Kamal",
            CustomerName = "Nimal Perera",
            CustomerPhone = "077-9998888",
            CustomerTin = "987654321",
            SaleTimeLocal = new DateTime(2026, 12, 27, 18, 10, 0),
            PaperWidth = PaperWidth.Mm80,
            Lines = new List<ReceiptLineItem>
            {
                new("Ceylon Gold Tea 400g", 2000, "PKT", 89000, 10000, 168000, "TEA-01")
            },
            SubtotalMinor = 178000,
            TotalDiscountMinor = 10000,
            TaxTotalMinor = 25627,
            TotalMinor = 168000,
            PaidMinor = 200000,
            ChangeMinor = 32000,
            Payments = new List<ReceiptPaymentLine> { new(PaymentMethod.Cash, 200000, null) },
            FooterMessage = "Come back soon!",
            ReturnPolicy = "Exchange within 7 days with original receipt."
        };

        var text = EscPosReceiptFormatter.FormatPlainText(receipt);

        Assert.Contains("TAX INVOICE", text);
        Assert.Contains("SUPERMART COLOMBO", text);
        Assert.Contains("Freshness You Can Trust", text);
        Assert.Contains("123 Galle Road", text);
        Assert.Contains("Colombo 03", text);
        Assert.Contains("Tel: 011-2345678", text);
        Assert.Contains("info@supermart.lk", text);
        Assert.Contains("www.supermart.lk", text);
        Assert.Contains("BRN: PV-998877", text);
        Assert.Contains("TIN: 123456789", text);
        Assert.Contains("26DEC_SMRT_00042", text);
        Assert.Contains("Nimal Perera", text);
        Assert.Contains("987654321", text);
        Assert.Contains("1. Ceylon Gold Tea 400g", text);
        Assert.DoesNotContain("[TEA-01]", text);
        Assert.DoesNotContain("TEA-01", text);
        Assert.Contains("YOU SAVED", text);
        Assert.Contains("Come back soon!", text);
        Assert.Contains("Exchange within 7 days", text);
    }
}
