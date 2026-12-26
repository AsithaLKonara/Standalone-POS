namespace RetailPOS.Core.Enums;

public enum BarcodeFormat
{
    Unknown = 0,
    Ean8 = 1,
    UpcA = 2,
    Ean13 = 3,
    Gtin14 = 4,       // ITF-14 / carton GTIN-14
    Gs1128 = 5,       // GS1-128 with Application Identifiers
    Gs1DataMatrix = 6,
    Plu = 7,          // 4-5 digit loose produce PLU
    Internal = 8
}

public enum BarcodeKind
{
    Unknown = 0,
    RegisteredGtin = 1,
    InternalStore = 2,
    VariableWeight = 3,
    PluProduce = 4,
    LogisticsCarton = 5
}

public enum BarcodeLookupCacheStatus
{
    Found = 1,
    NotFound = 2,
    Error = 3
}
