# BOM 成本試算引擎 · BOM Cost Engine

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)
![License](https://img.shields.io/badge/license-MIT-green)
![Tests](https://img.shields.io/badge/unit%20tests-35-brightgreen)
![Core deps](https://img.shields.io/badge/core%20dependencies-0-brightgreen)

多階 BOM 的成本展開與試算：遞迴展開結構、依六種計價方式決定每一筆單價、
再把材料／人工／製造／委外分別彙總。

> A multi-level BOM cost rollup engine. Explodes the structure recursively, resolves a unit
> price per line under six costing methods, and rolls material / labour / overhead /
> outsourcing up separately. The engine has zero dependencies — no web framework,
> no database driver — so the costing rules are unit-testable on their own.

**這個 Repo 內建示範資料，clone 下來直接跑就能操作，不需要資料庫。**

---

## 這是什麼

改寫自一套製造業 ERP 的成本分析模組。原始邏輯是 Delphi 單元（`GAMaterialCostSch.pas`），
先被移植成 C#，這裡再進一步**把資料存取抽成介面**。

原本的 C# 版本註解寫著「純 C# class，不依賴任何 Web 框架」——這句話只對了一半，
它仍然把 `SqlConnection` 直接寫在引擎裡。於是「損耗率有沒有算對」這種問題，
得先架一台 SQL Server、灌一套料件主檔才驗證得了。

抽出 `IBomDataSource` 之後，整條成本規則可以用十行程式碼驗證：

```csharp
var source = new InMemoryBomDataSource("TWD",
    goods: [Assembly("TOP"), Purchased("LEAF", lastBuy: 10m)],
    links: [new() { ParentCode = "TOP", PartCode = "LEAF", AssemblyQty = 100, LossRate = 0.05m }]);

var result = new BomCostEngine(source).Calculate("TOP", PriceMethod.LastBuy);

Assert.Equal(105m, result.Lines.Single().Quantity);   // 100 × (1 + 5%)
```

這個 repo 有 **35 個單元測試**，全部長這樣——不連資料庫、不起 Web 伺服器。

## 畫面

| 100 台的成本結構：階層縮排、替代料略過、外幣換算、採購單位換算一次看完 |
| :---: |
| ![成本結構](docs/screenshots/01-cost.png) |

| 壞資料：循環參照被擋下並列出警告 | 淺色主題 |
| :---: | :---: |
| ![警告](docs/screenshots/02-warnings.png) | ![淺色](docs/screenshots/03-light.png) |

## 三個階段

```
Calculate(型號, 計價方式, 數量, 是否排除替代料)
   │
   ├─ 1. 展開 BOM（遞迴）
   │     用量 = 組成分子 ÷ 組成分母 × (1 + 損耗率) × 上階用量
   │     · 深度上限 30 階
   │     · 循環參照偵測（祖先鏈）
   │     · 替代料群組去重
   │     · 採購件不再往下展開
   │
   ├─ 2. 逐筆定價
   │     · 依計價方式挑報價（數量級距、有效日期、廠商）
   │     · 報價單價 ÷ 採購單位換算率
   │     · 外幣 × 匯率換算成本位幣
   │
   └─ 3. 彙總
         · 材料 / 人工 / 製造 / 委外分開計
         · 含稅金額依每一筆自己的稅率算
         · 根型號自己的本階費用也要計入
```

## 六種計價方式

| 方式 | 取價來源 | 特別之處 |
| --- | --- | --- |
| 最近進貨單價 | 料件主檔 | 除以採購單位換算率 |
| 加權平均單價 | 料件主檔 | 一律本位幣，不做幣別換算 |
| 主要廠商單價 | 正式報價 | **只認主檔的主要廠商**；查無報價時回 0，不退回進貨價 |
| 最低報價 | 正式報價 | 符合級距與有效期的所有報價中取最低 |
| 最高報價 | 正式報價 | 同上取最高 |
| 最近報價 | 正式報價 | 同上取日期最新 |

## 幾個設計上的取捨

**用量的分母為 0 時算 0，不拋例外。**
BOM 的組成用量是「分子 ÷ 分母」（例如「每 100 台用 3 個」）。
分母是使用者輸入的欄位，總有一天會出現 0。一張 BOM 因為某一列填錯就整份算不出來，
比那一列算成 0 更糟——後者至少讓使用者看得到問題出在哪一列。

**循環參照偵測與深度上限是兩道獨立的保險。**
祖先鏈擋得住 A→B→A，但擋不住一路生成新料號的異常資料。
少了任何一道，壞掉的 BOM 會讓遞迴一路往下直到 `StackOverflowException`——
那種例外 `try/catch` 攔不住，整個處理程序會直接死掉，所以只能從源頭避免。

**祖先鏈在遞迴返回時要移除。**
`A` 底下有 `B1` 與 `B2`，兩者都用到 `C`。如果離開 `B1` 時沒把它從祖先鏈拿掉，
`C` 在 `B2` 底下就會被誤判成循環。這是遞迴 + 共用集合最容易寫錯的地方，
所以特地寫了一個測試盯著它。

**主要廠商模式查無報價時回 0，不退回最近進貨價。**
這條規則看起來像 bug，其實是刻意的。這個模式問的是「跟這家買要多少錢」，
沒有正式報價就是沒有答案。用進貨價頂替會讓試算結果看起來成立、實際卻是假的，
而報價單是要送到客戶手上的。回 0 加上一則警告，使用者才知道要去補報價。

**含稅金額依每一筆自己的稅率算。**
同一張 BOM 上有些料 0 稅、有些 5%（進口件與國內件混用時很常見）。
統一套一個稅率會讓含稅總額整個偏掉。

**報價單價要除以採購單位換算率。**
報價是「每採購單位」的金額（例如螺絲以 100 支一包報 470 元），
而 BOM 用量是基本單位（支）。忘了除的話，這一列會整整貴 100 倍。

> 這一條是我移植時真的漏掉的——示範資料一跑，材料成本從 7,919 變成 43,093 才發現。
> 修好之後補了兩個測試盯住它（`報價單價也要除以採購單位換算率`、`數量級距以採購單位判定並向上取整`）。

**數量級距以採購單位判定，並向上取整。**
需要 150 支、每包 100 支 → 1.5 包 → 適用的是「2 包」的級距，不是 1 包的。

**引擎的資料存取是同步的。**
BOM 展開是遞迴，混入非同步會讓遞迴與例外處理都變複雜，
而這裡的資料量小到不值得付這個代價。真實實作可以在建構資料來源時一次撈進記憶體
（一張 BOM 涉及的料件通常是數十到數百筆，一次查完比逐階往返資料庫快得多）。

## 快速開始

需要 [.NET SDK 10](https://dotnet.microsoft.com/download)。

```bash
git clone https://github.com/longwinerp/bom-cost-engine-demo.git
cd bom-cost-engine-demo
dotnet test                        # 35 個單元測試
dotnet run --project BomCost.Web   # http://localhost:5220
```

畫面上可以切換型號、生產數量、計價方式與替代料處理方式，並下載 CSV。

網址 hash 可以指定條件，方便把特定畫面分享給別人：

```text
http://localhost:5220/#method=MinQuote&qty=100&theme=light
```

| 參數 | 可用值 |
| --- | --- |
| `part` | `EB-1000`、`DEMO-LOOP-A` |
| `method` | `LastBuy`、`WeightedAverage`、`MainSupplier`、`MinQuote`、`MaxQuote`、`LastQuote` |
| `qty` | 生產數量 |
| `groups` | `0` 關閉替代料排除 |
| `theme` | `dark`、`light` |

## 示範資料

一台電動輔助自行車的四階 BOM。資料虛構，但刻意涵蓋每一個會讓成本算錯的情境：

| 情境 | 出現在 |
| --- | --- |
| 多階遞迴 | 車架組 → 焊接加工；動力模組 → 電池組 → 電芯 |
| 損耗率 | 輻條 5%、電芯 2% |
| 採購單位換算 | 輻條以 100 支一包報價、BOM 以支計量 |
| 外幣報價 | 中置馬達以日圓計價 |
| 不同稅率 | 馬達 0%、其餘 5% |
| 數量級距 | 多數料件有 1 / 20 / 50 / 1000 的級距 |
| 替代料群組 | 兩款電芯二選一 |
| 虛擬件 | 組裝耗材包（本身不產生成本，但會往下展開） |
| 循環參照 | `DEMO-LOOP-A` ⇄ `DEMO-LOOP-B` |

把生產數量從 1 調到 100，會看到單台成本因為數量級距而下降。

## 接自己的資料

實作 `IBomDataSource` 就好，引擎、端點與前端都不用動：

```csharp
public interface IBomDataSource
{
    string BaseCurrency { get; }
    Goods? FindGoods(string partCode);
    IReadOnlyList<BomLink> GetChildren(string parentCode);
    IReadOnlyList<PriceQuote> GetQuotes(string partCode);
    decimal GetExchangeRate(string from, string to, DateOnly asOf);
}
```

接著把 `Program.cs` 裡這一行換掉：

```csharp
builder.Services.AddSingleton<IBomDataSource>(_ => DemoData.Create());
```

## API

| 端點 | 說明 |
| --- | --- |
| `GET /health` | 健康檢查 |
| `GET /api/meta` | 本位幣、計價方式清單、可試算的型號 |
| `GET /api/cost` | 試算。參數：`partCode`、`method`、`quantity`、`excludeDuplicateGroups` |

查無型號回 `404`，不是 `500`。

## 專案結構

```text
BomCost.slnx
BomCost.Core/                  ★ 零相依：不引用任何套件、Web 框架或資料庫驅動
  Models.cs                    Goods / BomLink / PriceQuote / BomLine / CostResult
  IBomDataSource.cs            ★ 引擎取得資料的唯一管道
  BomCostEngine.cs             ★ 展開 → 定價 → 彙總
  InMemoryBomDataSource.cs     示範與測試用
  DemoData.cs                  ☆ 示範資料
BomCost.Tests/                 xunit，35 個測試
  BomCostEngineTests.cs
BomCost.Web/                   Minimal API + 原生 ES Modules，無建置流程
  Program.cs
  wwwroot/js/{app.js,render.js}
```

## 與正式版的差異

| 項目 | 正式版 | 本示範 |
| --- | --- | --- |
| 資料來源 | MSSQL（`Microsoft.Data.SqlClient`） | 記憶體示範資料 |
| 報表匯出 | Excel（ClosedXML） | CSV（前端產生） |
| 使用者管理 | 帳號、權限、歷程紀錄 | 無 |
| 匯率 | 依內部匯率模式取當日／月初／指定日 | 固定匯率表 |

引擎本身的展開與計價邏輯是一致的。

## 還沒做到的事

- **匯率只有單一日期。** 正式版支援「當日／月初／文件日」三種匯率模式，這裡簡化成固定表。
- **報價的挑選規則比正式版簡化。** 正式版還會比對報價單類型、生效狀態與結案旗標。
- **沒有快取。** 同一個料號在多階 BOM 中重複出現時會重複查詢；資料來源若是資料庫需要自己加。
- **`decimal` 的四捨五入沒有集中管理。** 目前依 .NET 預設行為，金額顯示才做進位。
  正式的成本系統應該明確定義每個階段的進位規則。

## 授權

[MIT](LICENSE)
