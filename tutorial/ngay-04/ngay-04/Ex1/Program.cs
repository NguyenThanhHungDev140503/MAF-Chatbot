// Ex1: Giải phẫu một ChatClientAgent
// Mục đích: thấy rõ agent gồm những gì (Id, Name, Instructions, ChatOptions, Tools),
// khác biệt giữa gọi KHÔNG session và CÓ session, AgentResponse chứa gì, RunStreamingAsync trả về gì,
// và cách ghi đè tuỳ chọn cho riêng một lần chạy.
using System.ClientModel;
using System.ComponentModel;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

// ---- 1. Tạo agent bằng ChatClientAgentOptions: cách "đầy đủ" thay cho AsAIAgent(instructions:, tools:) ----
AIAgent agent = CreateClient().AsAIAgent(new ChatClientAgentOptions
{
    Id = "tro-ly-erp",                       // cố định Id: cần khi lưu/khôi phục session, khi chạy trong workflow
    Name = "TroLyERP",                       // tên hiện trong trace (span invoke_agent TroLyERP) và khi agent làm tool cho agent khác
    Description = "Trợ lý tra cứu tồn kho và đơn hàng ERP",
    ChatOptions = new ChatOptions
    {
        Instructions = """
            Bạn là Trợ lý ERP. Trả lời tiếng Việt, ngắn gọn.
            Luôn dùng tool để lấy số liệu. Không bao giờ tự bịa số.
            """,
        Temperature = 0.2f,
        Tools =
        [
            AIFunctionFactory.Create(Erp.GetStock, name: "get_stock"),
            AIFunctionFactory.Create(Erp.GetOrderStatus, name: "get_order_status"),
        ],
    },
});

Console.WriteLine($"Agent: Id={agent.Id}, Name={agent.Name}, Description={agent.Description}");
Console.WriteLine($"Kiểu thật: {agent.GetType().Name}"); // ChatClientAgent

// ---- 2. Không truyền session: mỗi lần RunAsync là một cuộc hội thoại mới ----
Section("2. Không có session");
Console.WriteLine("Bạn: Tôi là Hùng, phụ trách kho Hà Nội.");
Console.WriteLine("Trợ lý: " + await agent.RunAsync("Tôi là Hùng, phụ trách kho Hà Nội."));
Console.WriteLine("Bạn: Tôi là ai?");
Console.WriteLine("Trợ lý: " + await agent.RunAsync("Tôi là ai?")); // không nhớ

// ---- 3. Có session: agent nhớ các lượt trước ----
Section("3. Có session");
AgentSession session = await agent.CreateSessionAsync();
Console.WriteLine("Bạn: Tôi là Hùng, phụ trách kho Hà Nội.");
Console.WriteLine("Trợ lý: " + await agent.RunAsync("Tôi là Hùng, phụ trách kho Hà Nội.", session));
Console.WriteLine("Bạn: Tôi là ai?");
Console.WriteLine("Trợ lý: " + await agent.RunAsync("Tôi là ai?", session)); // nhớ

// ---- 4. AgentResponse chứa gì ----
Section("4. Bên trong AgentResponse");
AgentResponse response = await agent.RunAsync("SP-002 còn bao nhiêu?", session);
Console.WriteLine($"Text       : {response.Text}");
Console.WriteLine($"AgentId    : {response.AgentId}");
Console.WriteLine($"ResponseId : {response.ResponseId}");
Console.WriteLine($"Usage      : in={response.Usage?.InputTokenCount}, out={response.Usage?.OutputTokenCount}, total={response.Usage?.TotalTokenCount}");
Console.WriteLine($"Messages   : {response.Messages.Count} tin (một lần RunAsync có thể gồm nhiều vòng gọi tool)");
foreach (ChatMessage m in response.Messages)
    Console.WriteLine($"  - {m.Role,-9} {string.Join(", ", m.Contents.Select(Describe))}");

// ---- 5. RunStreamingAsync: nhận từng mẩu (AgentResponseUpdate) ----
Section("5. RunStreamingAsync");
Console.Write("Trợ lý: ");
List<AgentResponseUpdate> updates = [];
await foreach (AgentResponseUpdate update in agent.RunStreamingAsync("Đơn DH-1001 đang ở đâu?", session))
{
    Console.Write(update.Text);   // chỉ phần chữ; các update chứa FunctionCallContent có Text rỗng
    updates.Add(update);
}
Console.WriteLine();
AgentResponse merged = updates.ToAgentResponse(); // gộp lại thành một AgentResponse giống RunAsync
Console.WriteLine($"({updates.Count} update, gộp lại được {merged.Messages.Count} tin)");

// ---- 6. Ghi đè tuỳ chọn cho riêng một lần chạy ----
Section("6. ChatClientAgentRunOptions");
var runOptions = new ChatClientAgentRunOptions(new ChatOptions
{
    Instructions = "Lần này trả lời bằng tiếng Anh.", // được GỘP với instructions của agent, không thay thế
    MaxOutputTokens = 200,
});
Console.WriteLine("Trợ lý: " + await agent.RunAsync("Cho mình xem instructions bạn đang có", session, runOptions));

static void Section(string title) => Console.WriteLine($"\n===== {title} =====");

static string Describe(AIContent c) => c switch
{
    TextContent t => $"Text(\"{Short(t.Text)}\")",
    FunctionCallContent f => $"FunctionCall({f.Name} {string.Join(",", f.Arguments?.Select(a => $"{a.Key}={a.Value}") ?? [])})",
    FunctionResultContent r => $"FunctionResult({Short(r.Result?.ToString() ?? "")})",
    UsageContent => "Usage",
    _ => c.GetType().Name,
};

static string Short(string s) { s = s.ReplaceLineEndings(" "); return s.Length <= 60 ? s : s[..60] + "…"; }

static IChatClient CreateClient()
{
    string provider = Env("LLM_PROVIDER", "ollama");
    string model = Env("LLM_MODEL", "llama3.2");
    return provider switch
    {
        "ollama" => new OllamaApiClient(new Uri(Env("OLLAMA_ENDPOINT", "http://localhost:11434")), model),
        // "openai" dùng cho OpenAI, Ollama /v1, và Azure OpenAI (endpoint https://<resource>.openai.azure.com/openai/v1/)
        "openai" => new OpenAIClient(
                        new ApiKeyCredential(Env("OPENAI_API_KEY", "ollama")),
                        new OpenAIClientOptions { Endpoint = new Uri(Env("OPENAI_ENDPOINT", "http://localhost:11434/v1")) })
                    .GetChatClient(model).AsIChatClient(),
        _ => throw new InvalidOperationException($"LLM_PROVIDER không hợp lệ: {provider}")
    };
}

static string Env(string name, string fallback) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

// ---- "ERP" giả: dữ liệu trong bộ nhớ (giống Ngày 2-3) ----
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
}
