// Ex4: Ôn Giai đoạn 0 bằng số liệu: chạy CÙNG một bộ câu hỏi ERP trên nhiều mô hình và so sánh
// - Có gọi đúng tool không (đúng tên, đúng tham số, không gọi thừa)?  - Câu trả lời có chứa đúng số liệu không?
// Chấm bằng bộ evaluation có sẵn của MAF (Grading.cs). Kiểm bộ chấm không cần Ollama: dotnet run -- --self-check
// - Độ trễ, số token vào/ra, số vòng gọi mô hình cho mỗi câu.
// Cấu hình: BENCH_MODELS="provider:model[@endpoint];..."  ví dụ
//   ollama:llama3.2;ollama:qwen2.5:7b;openai:gpt-4o-mini@https://<resource>.openai.azure.com/openai/v1/
// (provider openai dùng OPENAI_API_KEY; với Azure OpenAI là API key của resource). BENCH_REPEAT = số lần chạy mỗi câu (mặc định 5).
using System.ClientModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

Console.OutputEncoding = Encoding.UTF8;

if (args is ["--self-check"]) return await Grading.SelfCheckAsync(CreateAgent("ollama:khong-goi-that"));

string[] models = Env("BENCH_MODELS", "ollama:llama3.2;openai:gpt-4o-mini")
    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
if (!int.TryParse(Env("BENCH_REPEAT", "5"), out int repeat) || repeat < 1)
{
    Console.WriteLine("BENCH_REPEAT phải là số nguyên từ 1 trở lên.");
    return 1;
}

// Bộ câu hỏi chuẩn: câu hỏi, lời gọi tool mong đợi (tên + tham số), các regex phải khớp trong câu trả lời
// (\b8\b để "8" không khớp nhầm vào "M3", "SP-008"...)
BenchCase[] cases =
[
    new("Tồn đơn giản",   "SP-001 còn bao nhiêu?",            [Call("get_stock", "productCode", "SP-001")],        [@"\b124\b"]),
    new("Đơn hàng",       "Đơn DH-1002 khi nào giao?",        [Call("get_order_status", "orderCode", "DH-1002")],  [@"2026-12-15|15/12"]),
    new("Có tham số số",  "Mặt hàng nào sắp hết, dưới 10?",   [Call("list_low_stock", "threshold", "10")],           ["SP-002", "SP-003"]),
    new("Hai thực thể",   "So sánh tồn kho SP-002 và SP-003", [Call("get_stock", "productCode", "SP-002"), Call("get_stock", "productCode", "SP-003")], [@"\b8\b", @"\b3\b"]),
    new("Không cần tool", "Chào bạn, bạn giúp được gì?",      [],                                                  []),
];

List<BenchRow> rows = [];
foreach (string spec in models)
{
    AIAgent agent = CreateAgent(spec);
    Console.WriteLine($"\n### {spec}");
    try { await agent.RunAsync("Xin chào"); } // lượt khởi động: thời gian nạp model không tính vào độ trễ
    catch (Exception ex)
    {
        Console.WriteLine($"  Bỏ qua mô hình này, không gọi được: {ex.Message}");
        continue;
    }
    foreach (BenchCase c in cases)
    {
        for (int i = 0; i < repeat; i++)
        {
            AgentSession session = await agent.CreateSessionAsync(); // mỗi lần chạy một hội thoại mới, không lẫn ngữ cảnh
            var sw = Stopwatch.StartNew();
            AgentResponse r;
            try { r = await agent.RunAsync(c.Question, session); }
            catch (Exception ex)
            {
                Console.WriteLine($"  [{c.Name}] LỖI: {ex.GetType().Name}: {ex.Message}");
                rows.Add(new(spec, c.Name, false, c.MustContain.Length > 0 ? false : null, null));
                continue;
            }
            sw.Stop();

            (bool toolOk, bool? answerOk) = await Grading.GradeAsync(agent, c, r);
            int llmCalls = r.Messages.Count(m => m.Role == ChatRole.Assistant); // mỗi vòng gọi mô hình sinh 1 tin assistant
            rows.Add(new(spec, c.Name, toolOk, answerOk,
                new Metrics(sw.ElapsedMilliseconds, r.Usage?.InputTokenCount ?? 0, r.Usage?.OutputTokenCount ?? 0, llmCalls)));

            if (!toolOk || answerOk == false)
            {
                var called = r.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>()
                    .Select(f => $"{f.Name}({string.Join(",", f.Arguments?.Select(a => $"{a.Key}={a.Value}") ?? [])})");
                Console.WriteLine($"  [{c.Name}] tool={(toolOk ? "đúng" : "SAI")} (gọi: {string.Join(" ", called)}), số liệu={(answerOk == false ? "SAI" : "đúng")}");
            }
        }
    }
}

// ---- Bảng tổng hợp theo mô hình ----
// Lượt bị lỗi tính là SAI nhưng không tính vào độ trễ/token trung bình.
Console.WriteLine($"\n{"Mô hình",-28}| {"Tool đúng",9} | {"Số liệu đúng",12} | {"Lỗi",3} | {"Trễ TB ms",9} | {"Trễ max",7} | {"Token vào",9} | {"Token ra",8} | {"Vòng LLM",8}");
Console.WriteLine(new string('-', 116));
foreach (var g in rows.GroupBy(r => r.Model))
{
    var data = g.Where(x => x.AnswerOk is not null).ToList(); // câu không có số liệu thì không chấm cột này
    var ran = g.Select(x => x.Metrics).OfType<Metrics>().ToList();
    string timing = ran.Count == 0
        ? "(không lượt nào chạy được)"
        : $"{ran.Average(x => x.Ms),9:F0} | {ran.Max(x => x.Ms),7} | {ran.Average(x => x.InTok),9:F0} | {ran.Average(x => x.OutTok),8:F0} | {ran.Average(x => x.LlmCalls),8:F1}";
    Console.WriteLine($"{Trim(g.Key, 28),-28}| {g.Count(x => x.ToolOk),4}/{g.Count(),-4} | {data.Count(x => x.AnswerOk == true),7}/{data.Count,-4} | {g.Count() - ran.Count,3} | {timing}");
}

return 0;

static ExpectedToolCall Call(string tool, string argument, string value) => // giá trị viết dạng chữ, kể cả số
    new(tool, new Dictionary<string, object> { [argument] = value });

static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

static AIAgent CreateAgent(string spec)
{
    // spec = provider:model[@endpoint]; model có thể chứa ':' (qwen2.5:7b) nên chỉ tách ở dấu ':' đầu tiên
    if (spec.IndexOf(':') <= 0)
        throw new ArgumentException($"BENCH_MODELS sai ở '{spec}': cần dạng provider:model[@endpoint]");
    string provider = spec[..spec.IndexOf(':')];
    string rest = spec[(spec.IndexOf(':') + 1)..];
    string? endpoint = rest.Contains('@') ? rest[(rest.IndexOf('@') + 1)..] : null;
    string model = endpoint is null ? rest : rest[..rest.IndexOf('@')];

    IChatClient client = provider switch
    {
        "ollama" => new OllamaApiClient(new Uri(endpoint ?? Env("OLLAMA_ENDPOINT", "http://localhost:11434")), model),
        "openai" => new OpenAIClient(
                        new ApiKeyCredential(Env("OPENAI_API_KEY", "ollama")),
                        new OpenAIClientOptions { Endpoint = new Uri(endpoint ?? Env("OPENAI_ENDPOINT", "http://localhost:11434/v1")) })
                    .GetChatClient(model).AsIChatClient(),
        _ => throw new InvalidOperationException($"provider không hợp lệ: {provider}")
    };

    // Cùng instructions, cùng tool, Temperature = 0 để so sánh công bằng
    return client.AsAIAgent(new ChatClientAgentOptions
    {
        Name = "TroLyERP",
        ChatOptions = new ChatOptions
        {
            Instructions = """
                Bạn là Trợ lý ERP. Trả lời tiếng Việt, ngắn gọn.
                Luôn dùng tool để lấy số liệu, gọi tool cho TỪNG mã được hỏi. Không bao giờ tự bịa số.
                Câu trả lời phải nêu lại mã và số liệu lấy từ tool.
                """,
            Temperature = 0,
            Tools =
            [
                AIFunctionFactory.Create(Erp.GetStock, name: "get_stock"),
                AIFunctionFactory.Create(Erp.GetOrderStatus, name: "get_order_status"),
                AIFunctionFactory.Create(Erp.ListLowStock, name: "list_low_stock"),
            ],
        },
    });
}

static string Env(string name, string fallback) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

record BenchCase(string Name, string Question, ExpectedToolCall[] ExpectedTools, string[] MustContain);
record BenchRow(string Model, string Case, bool ToolOk, bool? AnswerOk, Metrics? Metrics); // Metrics = null khi lượt chạy bị lỗi
record Metrics(long Ms, long InTok, long OutTok, int LlmCalls);

static class Erp
{
    static readonly Dictionary<string, (string Name, int Qty, string Unit)> Stock = new()
    {
        ["SP-001"] = ("Bàn phím cơ K87", 124, "cái"),
        ["SP-002"] = ("Chuột không dây M3", 8, "cái"),
        ["SP-003"] = ("Màn hình 27 inch Q27", 3, "chiếc"),
        ["SP-004"] = ("Cáp HDMI 2m", 560, "sợi"),
    };

    static readonly Dictionary<string, (string Customer, string Status, string Eta)> Orders = new()
    {
        ["DH-1001"] = ("Công ty An Phát", "Đang giao", "2026-12-12"),
        ["DH-1002"] = ("Cửa hàng Minh Long", "Chờ xuất kho", "2026-12-15"),
    };

    [Description("Tra số lượng tồn kho hiện tại của một mã sản phẩm.")]
    public static object GetStock([Description("Mã sản phẩm, dạng SP-xxx")] string productCode)
    {
        string code = productCode.Trim().ToUpperInvariant();
        return Stock.TryGetValue(code, out var s)
            ? new { productCode = code, productName = s.Name, quantity = s.Qty, unit = s.Unit }
            : (object)new { productCode = code, error = "Không có mã này" }; // đừng trả quantity = 0: mô hình sẽ nói "còn 0"
    }

    [Description("Xem trạng thái và ngày giao dự kiến của một đơn bán hàng.")]
    public static object GetOrderStatus([Description("Mã đơn hàng, dạng DH-xxxx")] string orderCode)
    {
        string code = orderCode.Trim().ToUpperInvariant();
        return Orders.TryGetValue(code, out var o)
            ? new { orderCode = code, customer = o.Customer, status = o.Status, eta = o.Eta }
            : new { orderCode = code, customer = "", status = "Không tìm thấy", eta = "" };
    }

    [Description("Liệt kê các sản phẩm có tồn kho thấp hơn ngưỡng cho trước.")]
    public static object[] ListLowStock([Description("Ngưỡng số lượng, ví dụ 10")] int threshold) =>
        Stock.Where(kv => kv.Value.Qty < threshold)
             .Select(kv => (object)new { productCode = kv.Key, productName = kv.Value.Name, quantity = kv.Value.Qty })
             .ToArray();
}
