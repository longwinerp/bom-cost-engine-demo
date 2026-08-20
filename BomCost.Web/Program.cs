using System.Text.Json.Serialization;
using BomCost.Core;

var builder = WebApplication.CreateBuilder(args);

// 列舉以名稱序列化。前端要靠字面值判斷（例如 Resource === "Purchased"），
// 預設的數字形式一旦調整列舉順序就會靜默出錯。
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// 示範資料是唯讀且不可變的，整個處理程序共用一份即可。
// 換成真實資料來源時，這一行改成註冊 SQL 版的 IBomDataSource，
// 其餘程式碼（引擎、端點、前端）完全不動——這就是抽出介面的目的。
builder.Services.AddSingleton<IBomDataSource>(_ => DemoData.Create());
builder.Services.AddSingleton<BomCostEngine>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

/// 前端要知道有哪些計價方式、以及可以試算哪些型號。
app.MapGet("/api/meta", (IBomDataSource source) => Results.Ok(new
{
    baseCurrency = source.BaseCurrency,
    methods = Enum.GetValues<PriceMethod>().Select(m => new
    {
        value = m.ToString(),
        label = MethodLabel(m),
        note = MethodNote(m)
    }),
    roots = new[]
    {
        new { partCode = DemoData.RootPartCode, label = "電動輔助自行車（四階 BOM）" },
        new { partCode = DemoData.CircularPartCode, label = "循環參照示範件（壞資料）" }
    }
}));

app.MapGet("/api/cost", (
    string partCode,
    BomCostEngine engine,
    PriceMethod method = PriceMethod.MainSupplier,
    decimal quantity = 1m,
    bool excludeDuplicateGroups = true) =>
{
    var result = engine.Calculate(partCode, method, quantity, excludeDuplicateGroups);
    return result.Found ? Results.Ok(result) : Results.NotFound(new { message = result.Message });
});

app.Run();

static string MethodLabel(PriceMethod method) => method switch
{
    PriceMethod.LastBuy => "最近進貨單價",
    PriceMethod.WeightedAverage => "加權平均單價",
    PriceMethod.MainSupplier => "主要廠商單價",
    PriceMethod.MinQuote => "最低報價",
    PriceMethod.MaxQuote => "最高報價",
    PriceMethod.LastQuote => "最近報價",
    _ => method.ToString()
};

static string MethodNote(PriceMethod method) => method switch
{
    PriceMethod.LastBuy => "取料件主檔的最近進貨價，除以採購單位換算率。",
    PriceMethod.WeightedAverage => "取加權平均價，一律以本位幣計算，不做幣別換算。",
    PriceMethod.MainSupplier => "只認料件主檔的主要廠商報價。查無符合級距的報價時明確回 0，不退回進貨價。",
    PriceMethod.MinQuote => "所有符合數量級距與有效期的報價中取最低。",
    PriceMethod.MaxQuote => "所有符合數量級距與有效期的報價中取最高。",
    PriceMethod.LastQuote => "所有符合數量級距與有效期的報價中取日期最新的一筆。",
    _ => ""
};
