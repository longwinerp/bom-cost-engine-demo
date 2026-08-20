namespace BomCost.Core;

/// <summary>
/// 記憶體資料來源。示範模式與單元測試都用它。
///
/// 這個類別的存在本身就是抽出 <see cref="IBomDataSource"/> 的理由：
/// 有了它，「損耗率有沒有算對」「循環參照擋不擋得住」這種問題
/// 可以用十行程式碼驗證，而不必先架一台資料庫。
/// </summary>
public sealed class InMemoryBomDataSource : IBomDataSource
{
    private readonly Dictionary<string, Goods> _goods;
    private readonly ILookup<string, BomLink> _links;
    private readonly ILookup<string, PriceQuote> _quotes;
    private readonly Dictionary<(string From, string To), decimal> _rates;

    public InMemoryBomDataSource(
        string baseCurrency,
        IEnumerable<Goods> goods,
        IEnumerable<BomLink> links,
        IEnumerable<PriceQuote>? quotes = null,
        IEnumerable<(string From, string To, decimal Rate)>? rates = null)
    {
        BaseCurrency = baseCurrency;
        _goods = goods.ToDictionary(g => g.PartCode, StringComparer.OrdinalIgnoreCase);

        // 保留輸入順序：BOM 明細的先後順序會影響階層編號與替代料群組的取用結果。
        _links = links.OrderBy(l => l.Sequence).ToLookup(l => l.ParentCode, StringComparer.OrdinalIgnoreCase);
        _quotes = (quotes ?? []).ToLookup(q => q.PartCode, StringComparer.OrdinalIgnoreCase);

        _rates = new Dictionary<(string, string), decimal>();
        foreach (var (from, to, rate) in rates ?? [])
            _rates[(from.ToUpperInvariant(), to.ToUpperInvariant())] = rate;
    }

    public string BaseCurrency { get; }

    public Goods? FindGoods(string partCode) =>
        _goods.TryGetValue(partCode, out var goods) ? goods : null;

    public IReadOnlyList<BomLink> GetChildren(string parentCode) => [.. _links[parentCode]];

    public IReadOnlyList<PriceQuote> GetQuotes(string partCode) => [.. _quotes[partCode]];

    public decimal GetExchangeRate(string from, string to, DateOnly asOf)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return 1m;
        if (string.IsNullOrWhiteSpace(from)) return 1m;

        return _rates.TryGetValue((from.ToUpperInvariant(), to.ToUpperInvariant()), out var rate) ? rate : 0m;
    }
}
