namespace BomCost.Core;

/// <summary>
/// 料件的取得方式。決定兩件事：這一階要不要往下展開，以及成本記在哪個科目。
/// 數值沿用原 ERP 的 <c>Resource_</c> 欄位定義，不重新編號——
/// 重新編號會讓這份程式碼與資料庫、與舊 Delphi 報表對不起來。
/// </summary>
public enum PartResource
{
    /// <summary>自製件：往下展開，人工與製造費用計入。</summary>
    Assembly = 0,

    /// <summary>組合件：往下展開，人工與製造費用計入。</summary>
    Manufactured = 1,

    /// <summary>委外加工：往下展開，費用計入委外加工費。</summary>
    Outsourced = 2,

    /// <summary>採購件：不再展開，費用計入材料成本。</summary>
    Purchased = 3,

    /// <summary>虛擬件：往下展開，本身不產生成本（僅用於分組）。</summary>
    Virtual = 5
}

/// <summary>計價方式。</summary>
public enum PriceMethod
{
    /// <summary>最近進貨單價。</summary>
    LastBuy = 0,

    /// <summary>加權平均單價。一律以本位幣計算，不做幣別換算。</summary>
    WeightedAverage = 1,

    /// <summary>主要廠商單價。以料件主檔的主要廠商查正式報價；查不到不退回進貨價，明確回 0。</summary>
    MainSupplier = 2,

    /// <summary>符合數量級距的最低報價。</summary>
    MinQuote = 3,

    /// <summary>符合數量級距的最高報價。</summary>
    MaxQuote = 4,

    /// <summary>符合數量級距的最近一筆報價。</summary>
    LastQuote = 5
}

/// <summary>料件主檔。</summary>
public sealed record Goods
{
    public required string PartCode { get; init; }
    public string Description { get; init; } = "";
    public string Spec { get; init; } = "";
    public string Unit { get; init; } = "PCS";
    public PartResource Resource { get; init; } = PartResource.Purchased;

    /// <summary>本階人工費用（單位用量）。僅 <see cref="PartResource.Assembly"/> 與 <see cref="PartResource.Manufactured"/> 適用。</summary>
    public decimal LabCost { get; init; }

    /// <summary>本階製造費用（單位用量）。</summary>
    public decimal ManufacturingCost { get; init; }

    /// <summary>本階委外加工費（單位用量）。僅 <see cref="PartResource.Outsourced"/> 適用。</summary>
    public decimal OutsourcingCost { get; init; }

    /// <summary>最近進貨單價（報價單位）。</summary>
    public decimal LastPurchasePrice { get; init; }

    /// <summary>加權平均單價（本位幣）。</summary>
    public decimal WeightedAveragePrice { get; init; }

    /// <summary>
    /// 採購單位與基本單位的換算率。BOM 用量是基本單位，報價是採購單位，
    /// 兩者之間差這個倍數。為 0 時視為 1，否則整條計價會被除爆。
    /// </summary>
    public decimal PurchaseRate { get; init; } = 1m;

    public string Currency { get; init; } = "";
    public string MainSupplierCode { get; init; } = "";
    public string MainSupplierName { get; init; } = "";

    /// <summary>主要廠商的稅率，例如 0.05。不同廠商稅率不同，不能全域套一個值。</summary>
    public decimal TaxRate { get; init; }
}

/// <summary>BOM 的一條父子關係。</summary>
public sealed record BomLink
{
    public required string ParentCode { get; init; }
    public required string PartCode { get; init; }

    /// <summary>組成用量的分子。</summary>
    public decimal AssemblyQty { get; init; } = 1m;

    /// <summary>組成用量的分母（例如「每 100 台用 3 個」的 100）。為 0 時整條用量算 0。</summary>
    public decimal BaseQty { get; init; } = 1m;

    /// <summary>損耗率，例如 0.05 表示多備 5%。</summary>
    public decimal LossRate { get; init; }

    /// <summary>
    /// 替代料群組代號。同一群組只會取用第一筆——
    /// 用於「這個位置可以用 A 料或 B 料」的情境，避免重複計價。
    /// </summary>
    public string GroupCode { get; init; } = "";

    public string SupplierCode { get; init; } = "";
    public string SupplierName { get; init; } = "";
    public int Sequence { get; init; }
}

/// <summary>廠商報價。含數量級距與有效日期。</summary>
public sealed record PriceQuote
{
    public required string PartCode { get; init; }
    public string SupplierCode { get; init; } = "";
    public string SupplierName { get; init; } = "";

    /// <summary>單價（報價單位、報價幣別）。</summary>
    public decimal UnitPrice { get; init; }

    public string Currency { get; init; } = "";
    public decimal TaxRate { get; init; }

    /// <summary>此報價適用的最小數量（報價單位）。</summary>
    public decimal MinQty { get; init; }

    public DateOnly QuotedOn { get; init; }
    public DateOnly? ValidUntil { get; init; }

    public bool AppliesTo(decimal quantity, DateOnly asOf) =>
        quantity >= MinQty && QuotedOn <= asOf && (ValidUntil is null || ValidUntil >= asOf);
}

/// <summary>展開後的一條 BOM 明細，含該筆的用量、單價與分攤成本。</summary>
public sealed class BomLine
{
    public int Level { get; init; }

    /// <summary>階層編號，例如 <c>2.1.3</c>。</summary>
    public string Code { get; init; } = "";

    public string ParentCode { get; init; } = "";
    public string PartCode { get; init; } = "";
    public string Description { get; init; } = "";
    public string Spec { get; init; } = "";
    public string Unit { get; init; } = "";
    public PartResource Resource { get; init; }

    public decimal AssemblyQty { get; init; }
    public decimal BaseQty { get; init; }
    public decimal LossRate { get; init; }

    /// <summary>累計用量：沿著整條路徑相乘後的實際需求量。</summary>
    public decimal Quantity { get; init; }

    public string SupplierCode { get; set; } = "";
    public string SupplierName { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal ExchangeRate { get; set; } = 1m;

    /// <summary>單價（報價幣別）。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>單價（本位幣）。</summary>
    public decimal LocalUnitPrice { get; set; }

    public decimal TaxRate { get; set; }

    /// <summary>是否找到符合條件的正式報價。</summary>
    public bool QuoteFound { get; set; }

    /// <summary>用來比對數量級距的報價單位數量。</summary>
    public decimal QuoteQty { get; set; }

    public decimal MaterialCost { get; set; }
    public decimal LabCost { get; set; }
    public decimal ManufacturingCost { get; set; }
    public decimal OutsourcingCost { get; set; }

    public decimal CostExcludingTax { get; set; }
    public decimal CostIncludingTax { get; set; }

    public bool HasChildren { get; set; }

    /// <summary>是否偵測到循環參照。為 true 時此節點不再往下展開。</summary>
    public bool IsCircular { get; init; }

    /// <summary>因替代料群組重複而被略過的替代料，僅供畫面說明用，不計入成本。</summary>
    public bool SkippedByGroup { get; init; }
}

/// <summary>試算結果。</summary>
public sealed class CostResult
{
    public bool Found { get; set; }
    public string Message { get; set; } = "";
    public Goods? Header { get; set; }
    public List<BomLine> Lines { get; set; } = [];

    public decimal Quantity { get; set; } = 1m;
    public PriceMethod Method { get; set; }
    public string BaseCurrency { get; set; } = "";

    public decimal MaterialCostExcludingTax { get; set; }
    public decimal MaterialCostIncludingTax { get; set; }
    public decimal TotalLabCost { get; set; }
    public decimal TotalManufacturingCost { get; set; }
    public decimal TotalOutsourcingCost { get; set; }

    public decimal GrandTotalExcludingTax { get; set; }
    public decimal GrandTotalIncludingTax { get; set; }

    /// <summary>展開過程中遇到的問題，例如循環參照、找不到報價。</summary>
    public List<string> Warnings { get; set; } = [];
}
