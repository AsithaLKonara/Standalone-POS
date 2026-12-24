namespace RetailPOS.Application.Authorization;

public static class PermissionKeys
{
    public const string PosSell = "pos.sell";
    public const string PosDiscount = "pos.discount";
    public const string PosPriceOverride = "pos.price_override";
    public const string PosVoidSale = "pos.void_sale";
    public const string PosRefund = "pos.refund";
    public const string InventoryView = "inventory.view";
    public const string InventoryAdjust = "inventory.adjust";
    public const string InventoryPurchase = "inventory.purchase";
    public const string InventoryViewCost = "inventory.view_cost";
    public const string CustomersManage = "customers.manage";
    public const string CustomersCreditSale = "customers.credit_sale";
    public const string FinanceCashSession = "finance.cash_session";
    public const string FinanceExpenses = "finance.expenses";
    public const string FinanceViewProfit = "finance.view_profit";
    public const string ReportsView = "reports.view";
    public const string UsersManage = "users.manage";
    public const string SettingsManage = "settings.manage";
}
