namespace BomCost.Core;

/// <summary>
/// 引擎取得資料的唯一管道。
///
/// 原始版本把 <c>SqlConnection</c> 直接寫在引擎裡，於是這段成本邏輯
/// 只能連著一台 SQL Server 才跑得動——想驗證「損耗率有沒有算對」，
/// 得先準備一整套資料庫。抽出這層之後，引擎變成可以純粹用記憶體資料測試，
/// 也讓「換資料來源」跟「改成本規則」不再互相牽動。
///
/// 這層刻意設計成同步且無狀態：BOM 展開是遞迴的，
/// 混入非同步會讓遞迴與例外處理都變複雜，而資料量小到不值得為此付代價。
/// 真實實作可在建構時一次撈進記憶體（見 README 的說明）。
/// </summary>
public interface IBomDataSource
{
    /// <summary>本位幣別代碼，例如 <c>TWD</c>。</summary>
    string BaseCurrency { get; }

    /// <summary>查詢料件主檔。查無資料回傳 <c>null</c>。</summary>
    Goods? FindGoods(string partCode);

    /// <summary>取得某個父階的所有子件，依原始順序排列。</summary>
    IReadOnlyList<BomLink> GetChildren(string parentCode);

    /// <summary>取得某個料件的所有報價，由呼叫端依計價方式挑選。</summary>
    IReadOnlyList<PriceQuote> GetQuotes(string partCode);

    /// <summary>
    /// 匯率。<paramref name="from"/> 與 <paramref name="to"/> 相同時應回傳 1。
    /// 查不到時回傳 0，由引擎決定如何處理（目前是視為 1 並記錄警告）。
    /// </summary>
    decimal GetExchangeRate(string from, string to, DateOnly asOf);
}
