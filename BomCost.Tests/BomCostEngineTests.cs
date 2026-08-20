using BomCost.Core;
using Xunit;

namespace BomCost.Tests;

/// <summary>
/// 引擎的單元測試。每一個測試都自己組出最小的資料集，
/// 不依賴示範資料，也不依賴資料庫——這正是把資料存取抽成介面換來的東西。
/// </summary>
public class BomCostEngineTests
{
    private static readonly DateOnly Today = new(2026, 8, 19);

    private static InMemoryBomDataSource Source(
        IEnumerable<Goods> goods,
        IEnumerable<BomLink> links,
        IEnumerable<PriceQuote>? quotes = null,
        IEnumerable<(string, string, decimal)>? rates = null) =>
        new("TWD", goods, links, quotes, rates);

    private static Goods Assembly(string code, decimal lab = 0, decimal manu = 0) =>
        new() { PartCode = code, Description = code, Resource = PartResource.Assembly, LabCost = lab, ManufacturingCost = manu };

    private static Goods Purchased(string code, decimal lastBuy, decimal tax = 0m,
        string currency = "", decimal purchaseRate = 1m, decimal weightedAvg = 0m) =>
        new()
        {
            PartCode = code, Description = code, Resource = PartResource.Purchased,
            LastPurchasePrice = lastBuy, WeightedAveragePrice = weightedAvg, TaxRate = tax,
            Currency = currency, PurchaseRate = purchaseRate
        };

    // ─────────────────────────────────────────────────────────────
    // 用量計算
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void 用量沿著階層相乘()
    {
        var source = Source(
            [Assembly("TOP"), Assembly("MID"), Purchased("LEAF", 10m)],
            [
                new() { ParentCode = "TOP", PartCode = "MID", AssemblyQty = 3 },
                new() { ParentCode = "MID", PartCode = "LEAF", AssemblyQty = 4 }
            ]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);
        var leaf = result.Lines.Single(l => l.PartCode == "LEAF");

        Assert.Equal(12m, leaf.Quantity);          // 3 × 4
        Assert.Equal(120m, leaf.MaterialCost);     // 12 × 10
    }

    [Fact]
    public void 生產數量會等比例放大整張BOM()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("LEAF", 10m)],
            [new() { ParentCode = "TOP", PartCode = "LEAF", AssemblyQty = 2 }]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, quantity: 50m, asOf: Today);

        Assert.Equal(100m, result.Lines.Single().Quantity);
        Assert.Equal(1000m, result.MaterialCostExcludingTax);
    }

    [Fact]
    public void 損耗率會加到用量上()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("LEAF", 10m)],
            [new() { ParentCode = "TOP", PartCode = "LEAF", AssemblyQty = 100, LossRate = 0.05m }]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(105m, result.Lines.Single().Quantity);
    }

    [Fact]
    public void 分母為零時用量算零而不是拋例外()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("LEAF", 10m)],
            [new() { ParentCode = "TOP", PartCode = "LEAF", AssemblyQty = 5, BaseQty = 0 }]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(0m, result.Lines.Single().Quantity);
        Assert.Equal(0m, result.MaterialCostExcludingTax);
    }

    [Fact]
    public void 分母大於一時用量按比例縮小()
    {
        // 「每 100 台用 3 個」
        var source = Source(
            [Assembly("TOP"), Purchased("LEAF", 10m)],
            [new() { ParentCode = "TOP", PartCode = "LEAF", AssemblyQty = 3, BaseQty = 100 }]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, quantity: 100m, asOf: Today);

        Assert.Equal(3m, result.Lines.Single().Quantity);
    }

    // ─────────────────────────────────────────────────────────────
    // 遞迴安全
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void 循環參照會被擋下並記錄警告()
    {
        var source = Source(
            [Assembly("A"), Assembly("B")],
            [
                new() { ParentCode = "A", PartCode = "B" },
                new() { ParentCode = "B", PartCode = "A" }
            ]);

        var result = new BomCostEngine(source).Calculate("A", PriceMethod.LastBuy, asOf: Today);

        Assert.Contains(result.Lines, l => l.IsCircular);
        Assert.Contains(result.Warnings, w => w.Contains("循環參照"));
    }

    [Fact]
    public void 根型號自我參照也偵測得到()
    {
        var source = Source(
            [Assembly("A")],
            [new() { ParentCode = "A", PartCode = "A" }]);

        var result = new BomCostEngine(source).Calculate("A", PriceMethod.LastBuy, asOf: Today);

        Assert.Single(result.Lines);
        Assert.True(result.Lines[0].IsCircular);
    }

    [Fact]
    public void 兄弟節點共用同一個子件不算循環()
    {
        // A 底下有 B1 與 B2，兩者都用到 C。
        // 祖先鏈若在遞迴返回時沒有移除，C 會在第二次被誤判成循環。
        var source = Source(
            [Assembly("A"), Assembly("B1"), Assembly("B2"), Purchased("C", 10m)],
            [
                new() { ParentCode = "A", PartCode = "B1", Sequence = 1 },
                new() { ParentCode = "A", PartCode = "B2", Sequence = 2 },
                new() { ParentCode = "B1", PartCode = "C" },
                new() { ParentCode = "B2", PartCode = "C" }
            ]);

        var result = new BomCostEngine(source).Calculate("A", PriceMethod.LastBuy, asOf: Today);

        Assert.DoesNotContain(result.Lines, l => l.IsCircular);
        Assert.Equal(2, result.Lines.Count(l => l.PartCode == "C"));
        Assert.Equal(20m, result.MaterialCostExcludingTax);
    }

    [Fact]
    public void 採購件不會再往下展開()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("LEAF", 10m), Purchased("GHOST", 99m)],
            [
                new() { ParentCode = "TOP", PartCode = "LEAF" },
                new() { ParentCode = "LEAF", PartCode = "GHOST" }   // 採購件底下的結構應被忽略
            ]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Single(result.Lines);
        Assert.DoesNotContain(result.Lines, l => l.PartCode == "GHOST");
    }

    // ─────────────────────────────────────────────────────────────
    // 替代料群組
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void 同一替代料群組只取第一筆()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("A", 10m), Purchased("B", 20m)],
            [
                new() { ParentCode = "TOP", PartCode = "A", GroupCode = "G1", Sequence = 1 },
                new() { ParentCode = "TOP", PartCode = "B", GroupCode = "G1", Sequence = 2 }
            ]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(10m, result.MaterialCostExcludingTax);
        Assert.True(result.Lines.Single(l => l.PartCode == "B").SkippedByGroup);
    }

    [Fact]
    public void 關閉替代料排除時兩筆都計入()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("A", 10m), Purchased("B", 20m)],
            [
                new() { ParentCode = "TOP", PartCode = "A", GroupCode = "G1", Sequence = 1 },
                new() { ParentCode = "TOP", PartCode = "B", GroupCode = "G1", Sequence = 2 }
            ]);

        var result = new BomCostEngine(source)
            .Calculate("TOP", PriceMethod.LastBuy, excludeDuplicateGroups: false, asOf: Today);

        Assert.Equal(30m, result.MaterialCostExcludingTax);
    }

    [Fact]
    public void 沒有群組代號的料件不受排除影響()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("A", 10m), Purchased("B", 20m)],
            [
                new() { ParentCode = "TOP", PartCode = "A", Sequence = 1 },
                new() { ParentCode = "TOP", PartCode = "B", Sequence = 2 }
            ]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(30m, result.MaterialCostExcludingTax);
    }

    // ─────────────────────────────────────────────────────────────
    // 計價方式
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void 加權平均一律用本位幣不做換算()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("LEAF", lastBuy: 1000m, currency: "JPY", weightedAvg: 250m)],
            [new() { ParentCode = "TOP", PartCode = "LEAF" }],
            rates: [("JPY", "TWD", 0.21m)]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.WeightedAverage, asOf: Today);
        var leaf = result.Lines.Single();

        Assert.Equal("TWD", leaf.Currency);
        Assert.Equal(1m, leaf.ExchangeRate);
        Assert.Equal(250m, leaf.MaterialCost);
    }

    [Fact]
    public void 最低與最高報價會挑到不同筆()
    {
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", 100m) };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF" } };
        var quotes = new[]
        {
            new PriceQuote { PartCode = "LEAF", SupplierCode = "S1", UnitPrice = 90m, MinQty = 1, QuotedOn = new(2026, 1, 1) },
            new PriceQuote { PartCode = "LEAF", SupplierCode = "S2", UnitPrice = 110m, MinQty = 1, QuotedOn = new(2026, 2, 1) }
        };

        var engine = new BomCostEngine(Source(goods, links, quotes));

        Assert.Equal(90m, engine.Calculate("TOP", PriceMethod.MinQuote, asOf: Today).MaterialCostExcludingTax);
        Assert.Equal(110m, engine.Calculate("TOP", PriceMethod.MaxQuote, asOf: Today).MaterialCostExcludingTax);
        Assert.Equal(110m, engine.Calculate("TOP", PriceMethod.LastQuote, asOf: Today).MaterialCostExcludingTax);
    }

    [Fact]
    public void 數量級距不足時不會套用該報價()
    {
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", 100m) };
        var quotes = new[]
        {
            new PriceQuote { PartCode = "LEAF", SupplierCode = "S1", UnitPrice = 90m, MinQty = 1, QuotedOn = new(2026, 1, 1) },
            new PriceQuote { PartCode = "LEAF", SupplierCode = "S1", UnitPrice = 70m, MinQty = 1000, QuotedOn = new(2026, 1, 1) }
        };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF" } };
        var engine = new BomCostEngine(Source(goods, links, quotes));

        // 只做 1 台：拿不到 1000 個級距的價格
        Assert.Equal(90m, engine.Calculate("TOP", PriceMethod.MinQuote, quantity: 1m, asOf: Today).Lines.Single().UnitPrice);

        // 做 1000 台：級距成立
        Assert.Equal(70m, engine.Calculate("TOP", PriceMethod.MinQuote, quantity: 1000m, asOf: Today).Lines.Single().UnitPrice);
    }

    [Fact]
    public void 過期報價不會被採用()
    {
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", 100m) };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF" } };
        var quotes = new[]
        {
            new PriceQuote
            {
                PartCode = "LEAF", SupplierCode = "S1", UnitPrice = 50m, MinQty = 1,
                QuotedOn = new(2026, 1, 1), ValidUntil = new(2026, 3, 1)
            }
        };

        var result = new BomCostEngine(Source(goods, links, quotes))
            .Calculate("TOP", PriceMethod.MinQuote, asOf: Today);

        Assert.False(result.Lines.Single().QuoteFound);
        Assert.Equal(100m, result.Lines.Single().UnitPrice);   // 退回最近進貨價
    }

    [Fact]
    public void 主要廠商查無報價時回零而不是退回進貨價()
    {
        // 這是刻意的行為：主要廠商模式問的是「跟這家買要多少錢」，
        // 沒有正式報價就是沒有答案，用別的價格頂替會讓結果看起來成立、實際是假的。
        var goods = new[]
        {
            Assembly("TOP"),
            new Goods
            {
                PartCode = "LEAF", Resource = PartResource.Purchased,
                LastPurchasePrice = 100m, MainSupplierCode = "S1"
            }
        };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF" } };
        var quotes = new[]
        {
            // 有報價，但是別家廠商的
            new PriceQuote { PartCode = "LEAF", SupplierCode = "S9", UnitPrice = 88m, MinQty = 1, QuotedOn = new(2026, 1, 1) }
        };

        var result = new BomCostEngine(Source(goods, links, quotes))
            .Calculate("TOP", PriceMethod.MainSupplier, asOf: Today);

        Assert.Equal(0m, result.MaterialCostExcludingTax);
        Assert.False(result.Lines.Single().QuoteFound);
        Assert.Contains(result.Warnings, w => w.Contains("查無符合數量級距的報價"));
    }

    // ─────────────────────────────────────────────────────────────
    // 單位換算與幣別
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void 採購單位換算會影響單價與級距判定()
    {
        // 以 100 支一包、每包 480 元報價；BOM 需要 200 支。
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", lastBuy: 480m, purchaseRate: 100m) };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF", AssemblyQty = 200 } };

        var result = new BomCostEngine(Source(goods, links)).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);
        var leaf = result.Lines.Single();

        Assert.Equal(4.8m, leaf.UnitPrice);        // 480 / 100
        Assert.Equal(960m, leaf.MaterialCost);     // 200 × 4.8
    }

    [Fact]
    public void 報價單價也要除以採購單位換算率()
    {
        // 以「包」（100 支）報價 470 元，BOM 需要 200 支。
        // 忘了除的話會算成 200 × 470 = 94,000，整整貴 100 倍。
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", lastBuy: 480m, purchaseRate: 100m) };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF", AssemblyQty = 200 } };
        var quotes = new[]
        {
            new PriceQuote { PartCode = "LEAF", SupplierCode = "S1", UnitPrice = 470m, MinQty = 1, QuotedOn = new(2026, 1, 1) }
        };

        var result = new BomCostEngine(Source(goods, links, quotes))
            .Calculate("TOP", PriceMethod.MinQuote, asOf: Today);
        var leaf = result.Lines.Single();

        Assert.True(leaf.QuoteFound);
        Assert.Equal(4.7m, leaf.UnitPrice);
        Assert.Equal(940m, leaf.MaterialCost);   // 200 × 4.7
    }

    [Fact]
    public void 數量級距以採購單位判定並向上取整()
    {
        // 需要 150 支、每包 100 支 → 1.5 包 → 向上取整為 2 包，剛好構成 2 包的級距。
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", lastBuy: 480m, purchaseRate: 100m) };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF", AssemblyQty = 150 } };
        var quotes = new[]
        {
            new PriceQuote { PartCode = "LEAF", SupplierCode = "S1", UnitPrice = 500m, MinQty = 1, QuotedOn = new(2026, 1, 1) },
            new PriceQuote { PartCode = "LEAF", SupplierCode = "S1", UnitPrice = 460m, MinQty = 2, QuotedOn = new(2026, 1, 1) }
        };

        var result = new BomCostEngine(Source(goods, links, quotes))
            .Calculate("TOP", PriceMethod.MinQuote, asOf: Today);

        Assert.Equal(2m, result.Lines.Single().QuoteQty);
        Assert.Equal(4.6m, result.Lines.Single().UnitPrice);
    }

    [Fact]
    public void 採購單位換算率為零時視為一()
    {
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", lastBuy: 50m, purchaseRate: 0m) };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF" } };

        var result = new BomCostEngine(Source(goods, links)).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(50m, result.Lines.Single().UnitPrice);
    }

    [Fact]
    public void 外幣單價會換算成本位幣()
    {
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", lastBuy: 1000m, currency: "JPY") };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF" } };

        var result = new BomCostEngine(Source(goods, links, rates: [("JPY", "TWD", 0.21m)]))
            .Calculate("TOP", PriceMethod.LastBuy, asOf: Today);
        var leaf = result.Lines.Single();

        Assert.Equal(1000m, leaf.UnitPrice);
        Assert.Equal(210m, leaf.LocalUnitPrice);
        Assert.Equal(210m, leaf.MaterialCost);
    }

    [Fact]
    public void 查無匯率時以一計算並記錄警告()
    {
        var goods = new[] { Assembly("TOP"), Purchased("LEAF", lastBuy: 100m, currency: "EUR") };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "LEAF" } };

        var result = new BomCostEngine(Source(goods, links)).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(1m, result.Lines.Single().ExchangeRate);
        Assert.Contains(result.Warnings, w => w.Contains("查無匯率"));
    }

    // ─────────────────────────────────────────────────────────────
    // 稅與彙總
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void 含稅金額依每一筆自己的稅率計算()
    {
        var goods = new[]
        {
            Assembly("TOP"),
            Purchased("TAXED", lastBuy: 100m, tax: 0.05m),
            Purchased("FREE", lastBuy: 100m, tax: 0m)
        };
        var links = new[]
        {
            new BomLink { ParentCode = "TOP", PartCode = "TAXED", Sequence = 1 },
            new BomLink { ParentCode = "TOP", PartCode = "FREE", Sequence = 2 }
        };

        var result = new BomCostEngine(Source(goods, links)).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(200m, result.MaterialCostExcludingTax);
        Assert.Equal(205m, result.MaterialCostIncludingTax);   // 100×1.05 + 100×1.00
    }

    [Fact]
    public void 根型號的本階人工與製造費用要計入()
    {
        var source = Source(
            [Assembly("TOP", lab: 500m, manu: 300m), Purchased("LEAF", 100m)],
            [new() { ParentCode = "TOP", PartCode = "LEAF" }]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, quantity: 2m, asOf: Today);

        Assert.Equal(1000m, result.TotalLabCost);            // 500 × 2
        Assert.Equal(600m, result.TotalManufacturingCost);   // 300 × 2
        Assert.Equal(200m, result.MaterialCostExcludingTax);
        Assert.Equal(1800m, result.GrandTotalExcludingTax);
    }

    [Fact]
    public void 中間階的人工費用也會累加()
    {
        var source = Source(
            [Assembly("TOP", lab: 100m), Assembly("MID", lab: 50m), Purchased("LEAF", 10m)],
            [
                new() { ParentCode = "TOP", PartCode = "MID", AssemblyQty = 2 },
                new() { ParentCode = "MID", PartCode = "LEAF", AssemblyQty = 3 }
            ]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(200m, result.TotalLabCost);   // 根 100 + 中間階 50×2
        Assert.Equal(60m, result.MaterialCostExcludingTax);
    }

    [Fact]
    public void 委外加工費計入委外科目而非材料()
    {
        var goods = new[]
        {
            Assembly("TOP"),
            new Goods { PartCode = "OUT", Resource = PartResource.Outsourced, OutsourcingCost = 320m, TaxRate = 0.05m }
        };
        var links = new[] { new BomLink { ParentCode = "TOP", PartCode = "OUT" } };

        var result = new BomCostEngine(Source(goods, links)).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(0m, result.MaterialCostExcludingTax);
        Assert.Equal(320m, result.TotalOutsourcingCost);
        Assert.Equal(320m, result.GrandTotalExcludingTax);
        Assert.Equal(336m, result.GrandTotalIncludingTax);   // 320 × 1.05
    }

    [Fact]
    public void 虛擬件本身不產生成本但會往下展開()
    {
        var goods = new[]
        {
            Assembly("TOP"),
            new Goods { PartCode = "V", Resource = PartResource.Virtual, LabCost = 999m },
            Purchased("LEAF", 10m)
        };
        var links = new[]
        {
            new BomLink { ParentCode = "TOP", PartCode = "V" },
            new BomLink { ParentCode = "V", PartCode = "LEAF" }
        };

        var result = new BomCostEngine(Source(goods, links)).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Equal(0m, result.TotalLabCost);
        Assert.Equal(10m, result.MaterialCostExcludingTax);
        Assert.Contains(result.Lines, l => l.PartCode == "LEAF");
    }

    // ─────────────────────────────────────────────────────────────
    // 邊界
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void 查無主檔時回傳訊息而不是拋例外()
    {
        var result = new BomCostEngine(Source([], [])).Calculate("NOPE", PriceMethod.LastBuy, asOf: Today);

        Assert.False(result.Found);
        Assert.Contains("查無型號", result.Message);
    }

    [Fact]
    public void 數量小於等於零時視為一()
    {
        var source = Source(
            [Assembly("TOP"), Purchased("LEAF", 10m)],
            [new() { ParentCode = "TOP", PartCode = "LEAF" }]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, quantity: 0m, asOf: Today);

        Assert.Equal(1m, result.Quantity);
        Assert.Equal(10m, result.MaterialCostExcludingTax);
    }

    [Fact]
    public void 子件查無主檔時仍列出但不計成本()
    {
        var source = Source(
            [Assembly("TOP")],
            [new() { ParentCode = "TOP", PartCode = "MISSING" }]);

        var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy, asOf: Today);

        Assert.Single(result.Lines);
        Assert.Equal("（查無主檔）", result.Lines[0].Description);
        Assert.Equal(0m, result.MaterialCostExcludingTax);
    }

    [Fact]
    public void 展開深度超過上限時停止並記錄警告()
    {
        // 造一條長度超過 MaxDepth 的鏈，且每一階都是不同料號（循環偵測擋不住這種）
        var goods = new List<Goods>();
        var links = new List<BomLink>();
        for (var i = 0; i <= BomCostEngine.MaxDepth + 5; i++)
        {
            goods.Add(Assembly($"P{i}"));
            links.Add(new BomLink { ParentCode = $"P{i}", PartCode = $"P{i + 1}" });
        }
        goods.Add(Assembly($"P{BomCostEngine.MaxDepth + 6}"));

        var result = new BomCostEngine(Source(goods, links)).Calculate("P0", PriceMethod.LastBuy, asOf: Today);

        Assert.Contains(result.Warnings, w => w.Contains("展開深度超過"));
        Assert.True(result.Lines.Count <= BomCostEngine.MaxDepth + 2);
    }

    // ─────────────────────────────────────────────────────────────
    // 示範資料
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void 示範資料六種計價方式都算得出結果()
    {
        var engine = new BomCostEngine(DemoData.Create());

        foreach (var method in Enum.GetValues<PriceMethod>())
        {
            var result = engine.Calculate(DemoData.RootPartCode, method, asOf: Today);

            Assert.True(result.Found);
            Assert.NotEmpty(result.Lines);
            Assert.True(result.GrandTotalExcludingTax > 0, $"{method} 的總成本應大於 0");
            Assert.True(result.GrandTotalIncludingTax >= result.GrandTotalExcludingTax);
        }
    }

    [Fact]
    public void 示範資料的循環參照件會被擋下()
    {
        var result = new BomCostEngine(DemoData.Create())
            .Calculate(DemoData.CircularPartCode, PriceMethod.LastBuy, asOf: Today);

        Assert.True(result.Found);
        Assert.Contains(result.Warnings, w => w.Contains("循環參照"));
    }

    [Fact]
    public void 示範資料的替代料只計入一款電芯()
    {
        var result = new BomCostEngine(DemoData.Create())
            .Calculate(DemoData.RootPartCode, PriceMethod.LastBuy, asOf: Today);

        var cells = result.Lines.Where(l => l.PartCode.StartsWith("BT-401")).ToList();

        Assert.Equal(2, cells.Count);
        Assert.Single(cells, c => !c.SkippedByGroup);
    }
}
