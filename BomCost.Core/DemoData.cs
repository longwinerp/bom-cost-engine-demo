namespace BomCost.Core;

/// <summary>
/// ★ 示範資料：一台電動輔助自行車的四階 BOM。
///
/// 資料是虛構的，但刻意涵蓋每一個會讓成本算錯的情境：
///   · 多階遞迴（車架 → 焊接 → 管材）
///   · 損耗率（輻條 5%、電芯 2%）
///   · 採購單位換算（螺絲以「包」報價、BOM 以「支」計量）
///   · 外幣報價（中置馬達以日圓計價）
///   · 不同稅率（同一張 BOM 上 5% 與 0% 並存）
///   · 數量級距報價（買越多越便宜）
///   · 替代料群組（兩款電芯二選一）
///   · 循環參照（刻意留下的壞資料）
/// </summary>
public static class DemoData
{
    public const string RootPartCode = "EB-1000";
    public const string CircularPartCode = "DEMO-LOOP-A";

    public static InMemoryBomDataSource Create() => new(
        baseCurrency: "TWD",
        goods: Goods(),
        links: Links(),
        quotes: Quotes(),
        rates: [("JPY", "TWD", 0.21m), ("USD", "TWD", 31.5m)]);

    private static IEnumerable<Goods> Goods() =>
    [
        new() { PartCode = "EB-1000", Description = "電動輔助自行車", Spec = "26吋 / 250W", Unit = "台",
                Resource = PartResource.Assembly, LabCost = 850m, ManufacturingCost = 420m, TaxRate = 0.05m },

        // ── 車架組 ──
        new() { PartCode = "FR-200", Description = "車架組", Spec = "鋁合金 6061", Unit = "組",
                Resource = PartResource.Assembly, LabCost = 260m, ManufacturingCost = 140m, TaxRate = 0.05m },
        new() { PartCode = "FR-201", Description = "主上管", Spec = "Φ38×420mm", Unit = "支",
                Resource = PartResource.Purchased, LastPurchasePrice = 185m, WeightedAveragePrice = 178m,
                MainSupplierCode = "S001", MainSupplierName = "宏鋁金屬", TaxRate = 0.05m },
        new() { PartCode = "FR-202", Description = "後下叉", Spec = "Φ22×390mm", Unit = "支",
                Resource = PartResource.Purchased, LastPurchasePrice = 96m, WeightedAveragePrice = 92m,
                MainSupplierCode = "S001", MainSupplierName = "宏鋁金屬", TaxRate = 0.05m },
        new() { PartCode = "FR-900", Description = "車架焊接加工", Spec = "TIG 焊", Unit = "組",
                Resource = PartResource.Outsourced, OutsourcingCost = 320m, WeightedAveragePrice = 308m,
                MainSupplierCode = "S004", MainSupplierName = "全盛焊接", TaxRate = 0.05m },

        // ── 動力模組 ──
        new() { PartCode = "MT-300", Description = "動力模組", Spec = "250W 中置", Unit = "組",
                Resource = PartResource.Assembly, LabCost = 480m, ManufacturingCost = 300m, TaxRate = 0.05m },
        // 外幣報價：主檔以日圓計價，換算後才會進本位幣總額
        new() { PartCode = "MT-301", Description = "中置馬達", Spec = "250W / 36V", Unit = "顆",
                Resource = PartResource.Purchased, LastPurchasePrice = 12800m, WeightedAveragePrice = 2750m,
                Currency = "JPY", MainSupplierCode = "S002", MainSupplierName = "日進電機", TaxRate = 0m },
        new() { PartCode = "MT-302", Description = "控制器", Spec = "36V 15A", Unit = "個",
                Resource = PartResource.Purchased, LastPurchasePrice = 640m, WeightedAveragePrice = 615m,
                MainSupplierCode = "S003", MainSupplierName = "台微電控", TaxRate = 0.05m },

        // ── 電池組 ──
        new() { PartCode = "BT-400", Description = "電池組", Spec = "36V 10.4Ah", Unit = "組",
                Resource = PartResource.Assembly, LabCost = 380m, ManufacturingCost = 220m, TaxRate = 0.05m },
        // 替代料：同一群組二選一
        new() { PartCode = "BT-401", Description = "鋰電芯 A 款", Spec = "18650 2600mAh", Unit = "顆",
                Resource = PartResource.Purchased, LastPurchasePrice = 58m, WeightedAveragePrice = 56m,
                MainSupplierCode = "S005", MainSupplierName = "力元能源", TaxRate = 0.05m },
        new() { PartCode = "BT-401B", Description = "鋰電芯 B 款（替代）", Spec = "18650 2600mAh", Unit = "顆",
                Resource = PartResource.Purchased, LastPurchasePrice = 63m, WeightedAveragePrice = 61m,
                MainSupplierCode = "S006", MainSupplierName = "廣能電池", TaxRate = 0.05m },
        new() { PartCode = "BT-402", Description = "BMS 保護板", Spec = "10S 20A", Unit = "片",
                Resource = PartResource.Purchased, LastPurchasePrice = 210m, WeightedAveragePrice = 205m,
                MainSupplierCode = "S003", MainSupplierName = "台微電控", TaxRate = 0.05m },

        // ── 輪組 ──
        new() { PartCode = "WH-500", Description = "輪組", Spec = "26吋 前後對", Unit = "組",
                Resource = PartResource.Assembly, LabCost = 220m, ManufacturingCost = 110m, TaxRate = 0.05m },
        new() { PartCode = "WH-501", Description = "鋁圈", Spec = "26吋 36H", Unit = "個",
                Resource = PartResource.Purchased, LastPurchasePrice = 340m, WeightedAveragePrice = 332m,
                MainSupplierCode = "S001", MainSupplierName = "宏鋁金屬", TaxRate = 0.05m },
        // 採購單位換算：以 100 支一包報價，BOM 以支計量
        new() { PartCode = "WH-502", Description = "不鏽鋼輻條", Spec = "14G×264mm", Unit = "支",
                Resource = PartResource.Purchased, LastPurchasePrice = 480m, WeightedAveragePrice = 4.6m,
                PurchaseRate = 100m, MainSupplierCode = "S007", MainSupplierName = "順利五金", TaxRate = 0.05m },
        new() { PartCode = "WH-503", Description = "花鼓", Spec = "36H 快拆", Unit = "個",
                Resource = PartResource.Purchased, LastPurchasePrice = 275m, WeightedAveragePrice = 268m,
                MainSupplierCode = "S007", MainSupplierName = "順利五金", TaxRate = 0.05m },

        // ── 虛擬件：只用來分組，本身不產生成本 ──
        new() { PartCode = "AS-600", Description = "組裝耗材包", Spec = "（虛擬件）", Unit = "式",
                Resource = PartResource.Virtual },
        new() { PartCode = "AS-601", Description = "螺絲組", Spec = "M5 混合包", Unit = "包",
                Resource = PartResource.Purchased, LastPurchasePrice = 45m, WeightedAveragePrice = 43m,
                MainSupplierCode = "S007", MainSupplierName = "順利五金", TaxRate = 0m },

        // ── 刻意留下的壞資料：A 的子件是 B，B 的子件又是 A ──
        new() { PartCode = "DEMO-LOOP-A", Description = "循環參照示範件 A", Unit = "組",
                Resource = PartResource.Assembly, LabCost = 100m, TaxRate = 0.05m },
        new() { PartCode = "DEMO-LOOP-B", Description = "循環參照示範件 B", Unit = "組",
                Resource = PartResource.Assembly, LabCost = 80m, TaxRate = 0.05m }
    ];

    private static IEnumerable<BomLink> Links() =>
    [
        // EB-1000
        new() { ParentCode = "EB-1000", PartCode = "FR-200", AssemblyQty = 1, Sequence = 1 },
        new() { ParentCode = "EB-1000", PartCode = "MT-300", AssemblyQty = 1, Sequence = 2 },
        new() { ParentCode = "EB-1000", PartCode = "WH-500", AssemblyQty = 1, Sequence = 3 },
        new() { ParentCode = "EB-1000", PartCode = "AS-600", AssemblyQty = 1, Sequence = 4 },

        // FR-200
        new() { ParentCode = "FR-200", PartCode = "FR-201", AssemblyQty = 1, Sequence = 1, SupplierCode = "S001", SupplierName = "宏鋁金屬" },
        new() { ParentCode = "FR-200", PartCode = "FR-202", AssemblyQty = 2, Sequence = 2, SupplierCode = "S001", SupplierName = "宏鋁金屬" },
        new() { ParentCode = "FR-200", PartCode = "FR-900", AssemblyQty = 1, Sequence = 3 },

        // MT-300
        new() { ParentCode = "MT-300", PartCode = "MT-301", AssemblyQty = 1, Sequence = 1 },
        new() { ParentCode = "MT-300", PartCode = "MT-302", AssemblyQty = 1, Sequence = 2 },
        new() { ParentCode = "MT-300", PartCode = "BT-400", AssemblyQty = 1, Sequence = 3 },

        // BT-400：電芯 2% 損耗，A/B 款屬同一替代料群組
        new() { ParentCode = "BT-400", PartCode = "BT-401", AssemblyQty = 40, LossRate = 0.02m, GroupCode = "CELL", Sequence = 1 },
        new() { ParentCode = "BT-400", PartCode = "BT-401B", AssemblyQty = 40, LossRate = 0.02m, GroupCode = "CELL", Sequence = 2 },
        new() { ParentCode = "BT-400", PartCode = "BT-402", AssemblyQty = 1, Sequence = 3 },

        // WH-500：輻條每輪 36 支、共 2 輪，另加 5% 損耗
        new() { ParentCode = "WH-500", PartCode = "WH-501", AssemblyQty = 2, Sequence = 1 },
        new() { ParentCode = "WH-500", PartCode = "WH-502", AssemblyQty = 72, LossRate = 0.05m, Sequence = 2 },
        new() { ParentCode = "WH-500", PartCode = "WH-503", AssemblyQty = 2, Sequence = 3 },

        // AS-600（虛擬件）
        new() { ParentCode = "AS-600", PartCode = "AS-601", AssemblyQty = 1, Sequence = 1 },

        // 壞資料
        new() { ParentCode = "DEMO-LOOP-A", PartCode = "DEMO-LOOP-B", AssemblyQty = 1, Sequence = 1 },
        new() { ParentCode = "DEMO-LOOP-B", PartCode = "DEMO-LOOP-A", AssemblyQty = 1, Sequence = 1 }
    ];

    private static IEnumerable<PriceQuote> Quotes()
    {
        var q1 = new DateOnly(2026, 3, 10);
        var q2 = new DateOnly(2026, 6, 18);
        var q3 = new DateOnly(2026, 8, 5);

        return
        [
            // FR-201：兩家報價，且有數量級距 —— 最低／最高／最近會挑到不同筆
            new() { PartCode = "FR-201", SupplierCode = "S001", SupplierName = "宏鋁金屬", UnitPrice = 182m, TaxRate = 0.05m, MinQty = 1,   QuotedOn = q1 },
            new() { PartCode = "FR-201", SupplierCode = "S001", SupplierName = "宏鋁金屬", UnitPrice = 168m, TaxRate = 0.05m, MinQty = 100, QuotedOn = q2 },
            new() { PartCode = "FR-201", SupplierCode = "S008", SupplierName = "利鋒工業", UnitPrice = 175m, TaxRate = 0.05m, MinQty = 1,   QuotedOn = q3 },

            new() { PartCode = "FR-202", SupplierCode = "S001", SupplierName = "宏鋁金屬", UnitPrice = 94m,  TaxRate = 0.05m, MinQty = 1,   QuotedOn = q2 },
            new() { PartCode = "FR-202", SupplierCode = "S008", SupplierName = "利鋒工業", UnitPrice = 89m,  TaxRate = 0.05m, MinQty = 50,  QuotedOn = q3 },

            // MT-301：日圓報價
            new() { PartCode = "MT-301", SupplierCode = "S002", SupplierName = "日進電機", UnitPrice = 13200m, Currency = "JPY", TaxRate = 0m, MinQty = 1,  QuotedOn = q1 },
            new() { PartCode = "MT-301", SupplierCode = "S002", SupplierName = "日進電機", UnitPrice = 12400m, Currency = "JPY", TaxRate = 0m, MinQty = 20, QuotedOn = q3 },

            new() { PartCode = "MT-302", SupplierCode = "S003", SupplierName = "台微電控", UnitPrice = 628m, TaxRate = 0.05m, MinQty = 1,  QuotedOn = q2 },

            new() { PartCode = "BT-401", SupplierCode = "S005", SupplierName = "力元能源", UnitPrice = 57m, TaxRate = 0.05m, MinQty = 1,    QuotedOn = q1 },
            new() { PartCode = "BT-401", SupplierCode = "S005", SupplierName = "力元能源", UnitPrice = 52m, TaxRate = 0.05m, MinQty = 1000, QuotedOn = q3 },
            new() { PartCode = "BT-401", SupplierCode = "S006", SupplierName = "廣能電池", UnitPrice = 54m, TaxRate = 0.05m, MinQty = 500,  QuotedOn = q2 },

            new() { PartCode = "BT-402", SupplierCode = "S003", SupplierName = "台微電控", UnitPrice = 205m, TaxRate = 0.05m, MinQty = 1, QuotedOn = q2 },

            new() { PartCode = "WH-501", SupplierCode = "S001", SupplierName = "宏鋁金屬", UnitPrice = 336m, TaxRate = 0.05m, MinQty = 1, QuotedOn = q2 },
            // WH-502：以「包」（100 支）報價
            new() { PartCode = "WH-502", SupplierCode = "S007", SupplierName = "順利五金", UnitPrice = 470m, TaxRate = 0.05m, MinQty = 1,  QuotedOn = q2 },
            new() { PartCode = "WH-502", SupplierCode = "S007", SupplierName = "順利五金", UnitPrice = 442m, TaxRate = 0.05m, MinQty = 50, QuotedOn = q3 },
            new() { PartCode = "WH-503", SupplierCode = "S007", SupplierName = "順利五金", UnitPrice = 272m, TaxRate = 0.05m, MinQty = 1, QuotedOn = q1 },

            new() { PartCode = "AS-601", SupplierCode = "S007", SupplierName = "順利五金", UnitPrice = 44m, TaxRate = 0m, MinQty = 1, QuotedOn = q2 },

            // FR-900 委外：刻意不給正式報價，用來示範主要廠商模式查不到報價時的行為
            new() { PartCode = "MT-301-UNUSED", SupplierCode = "S002", SupplierName = "日進電機", UnitPrice = 1m, MinQty = 1, QuotedOn = q1 }
        ];
    }
}
