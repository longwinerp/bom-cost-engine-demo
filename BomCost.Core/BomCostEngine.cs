namespace BomCost.Core;

/// <summary>
/// BOM 成本試算引擎。
///
/// 邏輯移植自一套 ERP 的 Delphi 單元（<c>GAMaterialCostSch.pas</c>），
/// 這裡再進一步把資料存取抽成 <see cref="IBomDataSource"/>，
/// 讓整個成本規則不依賴任何資料庫或 Web 框架。
///
/// 三個階段：
///   1. 展開 BOM（遞迴，含深度上限與循環參照偵測）
///   2. 逐筆決定單價（依計價方式挑報價，換算幣別）
///   3. 彙總成本（材料 / 人工 / 製造 / 委外，未稅與含稅分別計）
/// </summary>
public sealed class BomCostEngine(IBomDataSource source)
{
    /// <summary>
    /// 展開深度上限。BOM 正常不會超過十幾階；超過通常代表資料有問題。
    /// 這個上限與循環偵測是兩道獨立的保險——循環偵測擋得住 A→B→A，
    /// 但擋不住 A→B→C→D…一路生成新料號的異常資料。
    /// </summary>
    public const int MaxDepth = 30;

    /// <summary>會繼續往下展開的取得方式。採購件是葉節點，不展開。</summary>
    private static readonly PartResource[] Expandable =
    [
        PartResource.Assembly,
        PartResource.Manufactured,
        PartResource.Outsourced,
        PartResource.Virtual
    ];

    /// <summary>
    /// 試算指定料號的成本。
    /// </summary>
    /// <param name="partCode">要試算的型號。</param>
    /// <param name="method">計價方式。</param>
    /// <param name="quantity">生產數量。BOM 內每一筆用量會等比例放大。</param>
    /// <param name="excludeDuplicateGroups">
    /// 同一替代料群組只取第一筆。用於「這個位置可以用 A 料或 B 料」的 BOM，
    /// 關閉時兩者都會被計入，總成本會偏高。
    /// </param>
    /// <param name="asOf">報價與匯率的基準日。</param>
    public CostResult Calculate(
        string partCode,
        PriceMethod method,
        decimal quantity = 1m,
        bool excludeDuplicateGroups = true,
        DateOnly? asOf = null)
    {
        var today = asOf ?? DateOnly.FromDateTime(DateTime.Today);
        var result = new CostResult
        {
            Method = method,
            BaseCurrency = source.BaseCurrency,
            Quantity = quantity <= 0 ? 1m : quantity
        };

        var header = source.FindGoods(partCode);
        if (header is null)
        {
            result.Found = false;
            result.Message = $"查無型號 {partCode} 的料件主檔。";
            return result;
        }

        result.Found = true;
        result.Header = header;

        // ── 1. 展開 ──
        // 祖先鏈一開始就放進根型號自己，這樣 BOM 若繞回根型號本身也偵測得到。
        var lines = new List<BomLine>();
        var usedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ancestors = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { partCode };

        Expand(partCode, "", result.Quantity, 0, lines, usedGroups, excludeDuplicateGroups, ancestors, result.Warnings);
        result.Lines = lines;

        // ── 2. 定價 ──
        foreach (var line in lines)
        {
            if (line.IsCircular || line.SkippedByGroup) continue;
            ResolveUnitPrice(line, method, today, result.Warnings);
        }

        // ── 3. 彙總 ──
        Rollup(result, header);

        return result;
    }

    // ─────────────────────────────────────────────────────────────
    // 1. 展開
    // ─────────────────────────────────────────────────────────────
    private void Expand(
        string parentCode, string codePrefix, decimal parentQty, int level,
        List<BomLine> lines, HashSet<string> usedGroups, bool excludeDuplicateGroups,
        HashSet<string> ancestors, List<string> warnings)
    {
        if (level > MaxDepth)
        {
            warnings.Add($"{parentCode} 的展開深度超過 {MaxDepth} 階，已停止往下展開。");
            return;
        }

        var seq = 0;
        foreach (var link in source.GetChildren(parentCode))
        {
            seq++;
            var code = string.IsNullOrEmpty(codePrefix) ? seq.ToString() : $"{codePrefix}.{seq}";
            var child = source.FindGoods(link.PartCode);

            // 替代料群組：同一群組只取第一筆。
            var duplicateGroup = excludeDuplicateGroups
                                 && !string.IsNullOrEmpty(link.GroupCode)
                                 && !usedGroups.Add(link.GroupCode);

            // 用量：分母為 0 時整條算 0，不讓除法炸掉。
            var quantity = link.BaseQty == 0
                ? 0m
                : link.AssemblyQty / link.BaseQty * (1 + link.LossRate) * parentQty;

            var circular = ancestors.Contains(link.PartCode);
            if (circular)
                warnings.Add($"偵測到循環參照：{parentCode} → {link.PartCode}，已停止往下展開。");

            var resource = child?.Resource ?? PartResource.Purchased;

            var line = new BomLine
            {
                Level = level,
                Code = code,
                ParentCode = parentCode,
                PartCode = link.PartCode,
                Description = child?.Description ?? "（查無主檔）",
                Spec = child?.Spec ?? "",
                Unit = child?.Unit ?? "",
                Resource = resource,
                AssemblyQty = link.AssemblyQty,
                BaseQty = link.BaseQty,
                LossRate = link.LossRate,
                Quantity = quantity,
                SupplierCode = link.SupplierCode,
                SupplierName = link.SupplierName,
                IsCircular = circular,
                SkippedByGroup = duplicateGroup
            };

            // 本階的人工／製造／委外費用隨用量放大。材料成本要等定價階段才知道。
            if (child is not null && !duplicateGroup && !circular)
            {
                if (resource is PartResource.Assembly or PartResource.Manufactured)
                {
                    line.LabCost = child.LabCost * quantity;
                    line.ManufacturingCost = child.ManufacturingCost * quantity;
                }
                else if (resource is PartResource.Outsourced)
                {
                    line.OutsourcingCost = child.OutsourcingCost * quantity;
                }
            }

            lines.Add(line);

            if (circular || duplicateGroup) continue;
            if (!Expandable.Contains(resource)) continue;

            var before = lines.Count;
            ancestors.Add(link.PartCode);
            Expand(link.PartCode, code, quantity, level + 1, lines, usedGroups, excludeDuplicateGroups, ancestors, warnings);
            ancestors.Remove(link.PartCode);   // 只在這條路徑上算祖先，兄弟節點不受影響
            line.HasChildren = lines.Count > before;
        }
    }

    // ─────────────────────────────────────────────────────────────
    // 2. 定價
    // ─────────────────────────────────────────────────────────────
    private void ResolveUnitPrice(BomLine line, PriceMethod method, DateOnly asOf, List<string> warnings)
    {
        var goods = source.FindGoods(line.PartCode);
        if (goods is null) return;

        // 採購單位換算率為 0 會讓後面整條除法失效，一律視為 1。
        var purchaseRate = goods.PurchaseRate == 0 ? 1m : goods.PurchaseRate;

        var supplierCode = line.SupplierCode;
        var supplierName = line.SupplierName;

        // 主要廠商模式必須完全依料件主檔的主要廠商，不可沿用 BOM 明細上的廠商——
        // BOM 上的廠商是「這次組裝打算跟誰買」，主檔上的才是「這個料的主力供應商」。
        if (method == PriceMethod.MainSupplier)
        {
            supplierCode = goods.MainSupplierCode;
            supplierName = goods.MainSupplierName;
        }
        else
        {
            if (string.IsNullOrEmpty(supplierCode)) supplierCode = goods.MainSupplierCode;
            if (string.IsNullOrEmpty(supplierName)) supplierName = goods.MainSupplierName;
        }

        // 基礎單價：先給一個不依賴報價的值，後面若找到報價再覆寫。
        decimal unitPrice;
        string currency;
        var taxRate = goods.TaxRate;

        if (method == PriceMethod.WeightedAverage)
        {
            unitPrice = goods.WeightedAveragePrice;
            currency = source.BaseCurrency;   // 加權平均本來就是本位幣，不再換算
        }
        else if (line.Resource == PartResource.Outsourced)
        {
            unitPrice = goods.OutsourcingCost / purchaseRate;
            currency = string.IsNullOrWhiteSpace(goods.Currency) ? source.BaseCurrency : goods.Currency;
        }
        else
        {
            unitPrice = goods.LastPurchasePrice / purchaseRate;
            currency = string.IsNullOrWhiteSpace(goods.Currency) ? source.BaseCurrency : goods.Currency;
        }

        // 需要查正式報價的四種模式。
        if (method is PriceMethod.MainSupplier or PriceMethod.MinQuote
            or PriceMethod.MaxQuote or PriceMethod.LastQuote)
        {
            // 報價的級距數量是採購單位，BOM 用量是基本單位，換算後向上取整——
            // 需要 2.3 個採購單位時，適用的是 3 個的級距，不是 2 個的。
            var quoteQty = Math.Ceiling(line.Quantity / purchaseRate);
            line.QuoteQty = quoteQty;

            var quote = SelectQuote(line.PartCode, method, supplierCode, quoteQty, asOf);

            if (quote is not null)
            {
                // 報價是「每採購單位」的金額，而 line.Quantity 是基本單位——
                // 這裡忘了除，以 100 支一包報價的料件會整整貴 100 倍。
                unitPrice = quote.UnitPrice / purchaseRate;
                taxRate = quote.TaxRate;
                currency = string.IsNullOrWhiteSpace(quote.Currency) ? source.BaseCurrency : quote.Currency;
                line.QuoteFound = true;

                if (!string.IsNullOrEmpty(quote.SupplierCode))
                {
                    supplierCode = quote.SupplierCode;
                    supplierName = quote.SupplierName;
                }
            }
            else if (method == PriceMethod.MainSupplier)
            {
                // 刻意不退回最近進貨價。主要廠商模式的用途是「跟這家買要多少錢」，
                // 沒有正式報價就是沒有答案；用別的價格頂替會讓試算結果看起來成立、實際卻是假的。
                unitPrice = 0m;
                taxRate = 0m;
                line.QuoteFound = false;
                warnings.Add($"{line.PartCode} 在主要廠商模式下查無符合數量級距的報價，單價以 0 計。");
            }
        }

        var rate = source.GetExchangeRate(currency, source.BaseCurrency, asOf);
        if (rate <= 0)
        {
            warnings.Add($"{line.PartCode} 的幣別 {currency} 查無匯率，以 1 計算。");
            rate = 1m;
        }

        line.SupplierCode = supplierCode;
        line.SupplierName = supplierName;
        line.Currency = currency;
        line.ExchangeRate = rate;
        line.UnitPrice = unitPrice;
        line.LocalUnitPrice = unitPrice * rate;
        line.TaxRate = taxRate;

        switch (line.Resource)
        {
            case PartResource.Purchased:
                line.MaterialCost = line.Quantity * unitPrice * rate;
                break;

            case PartResource.Outsourced:
                line.OutsourcingCost = line.Quantity * unitPrice * rate;
                break;

            default:
                // 自製／組合件的人工與製造費用在展開時已乘上用量，這裡只補幣別換算。
                line.LabCost *= rate;
                line.ManufacturingCost *= rate;
                break;
        }

        // 依「這一筆自己的稅率」計算，不是全域套一個值——
        // 同一張 BOM 上有些料 0 稅、有些 5%，統一套用會讓含稅總額整個偏掉。
        line.CostExcludingTax = line.MaterialCost + line.OutsourcingCost;
        line.CostIncludingTax = line.CostExcludingTax * (1 + line.TaxRate);
    }

    /// <summary>依計價方式從候選報價中挑一筆。挑不到回傳 <c>null</c>。</summary>
    private PriceQuote? SelectQuote(
        string partCode, PriceMethod method, string supplierCode, decimal quoteQty, DateOnly asOf)
    {
        var candidates = source.GetQuotes(partCode)
            .Where(q => q.AppliesTo(quoteQty, asOf))
            .ToList();

        if (method == PriceMethod.MainSupplier)
            candidates = candidates
                .Where(q => q.SupplierCode.Equals(supplierCode, StringComparison.OrdinalIgnoreCase))
                .ToList();

        if (candidates.Count == 0) return null;

        return method switch
        {
            // 同一廠商可能有多筆不同級距的報價，取最貼近需求量的那一筆（級距最大但仍適用）。
            PriceMethod.MainSupplier => candidates.OrderByDescending(q => q.MinQty).ThenByDescending(q => q.QuotedOn).First(),
            PriceMethod.MinQuote => candidates.OrderBy(q => q.UnitPrice).ThenByDescending(q => q.QuotedOn).First(),
            PriceMethod.MaxQuote => candidates.OrderByDescending(q => q.UnitPrice).ThenByDescending(q => q.QuotedOn).First(),
            PriceMethod.LastQuote => candidates.OrderByDescending(q => q.QuotedOn).ThenBy(q => q.UnitPrice).First(),
            _ => null
        };
    }

    // ─────────────────────────────────────────────────────────────
    // 3. 彙總
    // ─────────────────────────────────────────────────────────────
    private static void Rollup(CostResult result, Goods header)
    {
        // 根型號自己的本階費用也要算進去——它不是 BOM 的一列，容易被漏掉。
        decimal rootLab = 0, rootManu = 0, rootOutsourcing = 0;

        if (header.Resource is PartResource.Assembly or PartResource.Manufactured)
        {
            rootLab = header.LabCost * result.Quantity;
            rootManu = header.ManufacturingCost * result.Quantity;
        }
        else if (header.Resource is PartResource.Outsourced)
        {
            rootOutsourcing = header.OutsourcingCost * result.Quantity;
        }

        decimal material = 0, materialWithTax = 0;
        decimal lab = 0, manufacturing = 0, outsourcing = 0, outsourcingWithTax = 0;

        foreach (var line in result.Lines)
        {
            if (line.IsCircular || line.SkippedByGroup) continue;

            material += line.MaterialCost;
            materialWithTax += line.MaterialCost * (1 + line.TaxRate);
            lab += line.LabCost;
            manufacturing += line.ManufacturingCost;
            outsourcing += line.OutsourcingCost;
            outsourcingWithTax += line.OutsourcingCost * (1 + line.TaxRate);
        }

        result.MaterialCostExcludingTax = material;
        result.MaterialCostIncludingTax = materialWithTax;
        result.TotalLabCost = rootLab + lab;
        result.TotalManufacturingCost = rootManu + manufacturing;
        result.TotalOutsourcingCost = rootOutsourcing + outsourcing;

        result.GrandTotalExcludingTax =
            rootLab + rootManu + rootOutsourcing + material + lab + manufacturing + outsourcing;

        // 人工與製造費用是內部成本，不課稅；只有材料與委外要加稅。
        result.GrandTotalIncludingTax =
            rootLab + rootManu + (rootOutsourcing * (1 + header.TaxRate))
            + materialWithTax + lab + manufacturing + outsourcingWithTax;
    }
}
