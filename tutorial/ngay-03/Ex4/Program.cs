// Ex4: Agent MAF đầy đủ "đồ nghề" của ngày 3: 3 loại middleware + OpenTelemetry + structured output (RunAsync<T>)
// Mục đích: một agent ERP vừa gọi tool, vừa trả về object C# để in bảng, mọi bước đều có log/trace.
using System.ClientModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;
using OpenTelemetry;
using OpenTelemetry.Trace;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

const string SourceName = "ErpChatbot";
using TracerProvider tracerProvider = Sdk.CreateTracerProviderBuilder()
    .AddSource(SourceName)
    .AddProcessor(new OneLineSpanPrinter())
    .Build();

string currentUserRole = Environment.GetEnvironmentVariable("ERP_ROLE") ?? "kho"; // thử ERP_ROLE=sales

// Lớp IChatClient: telemetry cho từng lần gọi mô hình (span "chat ...")
IChatClient chatClient = CreateClient()
    .AsBuilder()
    .UseOpenTelemetry(sourceName: SourceName) // EnableSensitiveData mặc định false: không trùng nội dung với span agent
    .Build();

AIAgent baseAgent = chatClient.AsAIAgent(
    name: "TroLyERP",
    instructions: """
        Bạn là Trợ lý ERP. Trả lời tiếng Việt, ngắn gọn.
        Luôn dùng tool để lấy số liệu tồn kho. Không bao giờ tự bịa số.
        """,
    tools:
    [
        AIFunctionFactory.Create(Erp.GetStock, name: "get_stock"),
        AIFunctionFactory.Create(Erp.ListLowStock, name: "list_low_stock"),
    ]);

AIAgent agent = baseAgent
    .AsBuilder()
    // (1) Agent run middleware: bọc mỗi lần RunAsync. Chỗ để ghi nhật ký kiểm toán (ai hỏi gì, mất bao lâu).
    .Use(runFunc: async (messages, session, options, inner, ct) =>
    {
        var sw = Stopwatch.StartNew();
        AgentResponse response = await inner.RunAsync(messages, session, options, ct);
        Console.WriteLine($"   [audit] role={currentUserRole} hỏi \"{messages.LastOrDefault()?.Text}\" -> {response.Messages.Count} tin, {sw.ElapsedMilliseconds} ms");
        return response;
    }, runStreamingFunc: null)
    // (2) Function calling middleware: bọc mỗi lần agent chạy tool. Chỗ để kiểm tra quyền theo vai trò người dùng.
    .Use(async (callingAgent, ctx, next, ct) =>
    {
        if (currentUserRole == "sales" && ctx.Function.Name == "list_low_stock")
        {
            Console.WriteLine($"   [quyền] chặn {ctx.Function.Name} cho role {currentUserRole}");
            return "Người dùng không có quyền xem báo cáo tồn kho thấp.";
        }
        Console.WriteLine($"   [tool] {ctx.Function.Name}({string.Join(", ", ctx.Arguments.Select(a => $"{a.Key}={a.Value}"))})");
        return await next(ctx, ct);
    })
    // (3) Telemetry cấp agent: span "invoke_agent TroLyERP" làm cha của các span chat/execute_tool
    .UseOpenTelemetry(sourceName: SourceName)
    .Build();

AgentSession session = await agent.CreateSessionAsync();

// ---- Lượt 1: structured output. RunAsync<T> đặt ResponseFormat = JSON schema của T và deserialize giúp bạn ----
Console.WriteLine("Bạn: Mặt hàng nào sắp hết, dưới 10?");
AgentResponse<LowStockReport> report = await agent.RunAsync<LowStockReport>("Mặt hàng nào sắp hết, dưới 10?", session);
LowStockReport r = report.Result;
Console.WriteLine($"\nBÁO CÁO TỒN KHO THẤP (ngưỡng {r.Threshold})");
Console.WriteLine($"  {"Mã SP",-8}| {"Tên sản phẩm",-24}| {"Tồn",5}");
Console.WriteLine($"  {new string('-', 8)}+-{new string('-', 24)}+-{new string('-', 5)}");
foreach (LowStockItem i in r.Items)
    Console.WriteLine($"  {i.ProductCode,-8}| {i.ProductName,-24}| {i.Quantity,5}");
Console.WriteLine($"  Nhận xét: {r.Summary}");

// ---- Lượt 2: hỏi tiếp bằng chữ trong CÙNG session: agent nhớ ngữ cảnh lượt 1 ----
Console.WriteLine("\nBạn: SP-003 còn đúng bao nhiêu?");
AgentResponse answer = await agent.RunAsync("SP-003 còn đúng bao nhiêu?", session);
Console.WriteLine($"Trợ lý: {answer.Text}");

static IChatClient CreateClient()
{
    string provider = Env("LLM_PROVIDER", "ollama");
    string model = Env("LLM_MODEL", "llama3.2");
    return provider switch
    {
        "ollama" => new OllamaApiClient(new Uri(Env("OLLAMA_ENDPOINT", "http://localhost:11434")), model),
        "openai" => new OpenAIClient(
                        new ApiKeyCredential(Env("OPENAI_API_KEY", "ollama")),
                        new OpenAIClientOptions { Endpoint = new Uri(Env("OPENAI_ENDPOINT", "http://localhost:11434/v1")) })
                    .GetChatClient(model).AsIChatClient(),
        _ => throw new InvalidOperationException($"LLM_PROVIDER không hợp lệ: {provider}")
    };
}

static string Env(string name, string fallback) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

[Description("Báo cáo các mặt hàng tồn kho thấp")]
record LowStockReport(
    [property: Description("Ngưỡng số lượng đã dùng")] int Threshold,
    [property: Description("Danh sách mặt hàng dưới ngưỡng, lấy từ tool")] List<LowStockItem> Items,
    [property: Description("Một câu nhận xét ngắn cho trưởng kho")] string Summary);

record LowStockItem(string ProductCode, string ProductName, int Quantity);

sealed class OneLineSpanPrinter : BaseProcessor<Activity>
{
    public override void OnEnd(Activity a)
    {
        int depth = 0;
        for (Activity? p = a.Parent; p is not null; p = p.Parent) depth++;
        string? Tag(string k) => a.GetTagItem(k)?.ToString();
        string tokens = Tag("gen_ai.usage.input_tokens") is { } i ? $" token {i}/{Tag("gen_ai.usage.output_tokens")}" : "";
        Console.WriteLine($"   [span]{new string(' ', depth * 2)} {a.DisplayName}  {a.Duration.TotalMilliseconds:F0} ms{tokens}");
    }
}

static class Erp
{
    static readonly Dictionary<string, (string Name, int Qty)> Stock = new()
    {
        ["SP-001"] = ("Bàn phím cơ K87", 124),
        ["SP-002"] = ("Chuột không dây M3", 8),
        ["SP-003"] = ("Màn hình 27 inch Q27", 3),
        ["SP-004"] = ("Cáp HDMI 2m", 560),
    };

    [Description("Tra số lượng tồn kho hiện tại của một mã sản phẩm.")]
    public static object GetStock([Description("Mã sản phẩm, dạng SP-xxx")] string productCode) =>
        Stock.TryGetValue(productCode.Trim().ToUpperInvariant(), out var s)
            ? new { productCode, productName = s.Name, quantity = s.Qty }
            : new { productCode, productName = "(không tìm thấy)", quantity = 0 };

    [Description("Liệt kê các sản phẩm có tồn kho thấp hơn ngưỡng cho trước.")]
    public static object[] ListLowStock([Description("Ngưỡng số lượng, ví dụ 10")] int threshold) =>
        Stock.Where(kv => kv.Value.Qty < threshold)
             .Select(kv => (object)new { productCode = kv.Key, productName = kv.Value.Name, quantity = kv.Value.Qty })
             .ToArray();
}
