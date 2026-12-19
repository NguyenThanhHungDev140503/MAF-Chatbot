// Ex2: ErpChat nhiều lượt bằng AIAgent + AgentSession (đầu ra "Xong khi" của Giai đoạn 1)
// So với Ngày 1 (tự giữ List<ChatMessage>), giờ session lo việc nhớ lịch sử.
// Thêm: lưu session ra file và mở lại sau khi tắt chương trình, xem lịch sử, rút gọn phần gửi cho mô hình (compaction).
// Lệnh: /new  /save [file]  /load [file]  /history  /exit
using System.ClientModel;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

const int MaxTurnsToModel = 10;

AIAgent agent = CreateClient().AsAIAgent(new ChatClientAgentOptions
{
    Id = "tro-ly-erp",
    Name = "TroLyERP",
    ChatOptions = new ChatOptions
    {
        Instructions = """
            Bạn là Trợ lý ERP. Trả lời tiếng Việt, ngắn gọn.
            Luôn dùng tool để lấy số liệu. Không bao giờ tự bịa số.
            Nếu người dùng nói "nó", "mặt hàng đó", hãy hiểu theo mã đã nhắc ở các câu trước.
            """,
        Tools =
        [
            AIFunctionFactory.Create(Erp.GetStock, name: "get_stock"),
            AIFunctionFactory.Create(Erp.GetOrderStatus, name: "get_order_status"),
            AIFunctionFactory.Create(Erp.ListLowStock, name: "list_low_stock"),
        ],
    },
    // Hội thoại dài làm tràn context và tốn token, nên chỉ GỬI 10 lượt gần nhất cho mô hình. Lịch sử lưu vẫn đủ.
    // Tài liệu MAF gợi ý gắn ở tầng chat client (.AsBuilder().UseAIContextProviders), nhưng ở bản 1.29 cách đó
    // làm MẤT câu hỏi của người dùng khỏi lịch sử khi có gọi tool (đã thử), nên gắn ở đây.
    // Giới hạn: không cắt giữa vòng gọi tool của một lượt; đừng thêm chiến lược tóm tắt ở vị trí này
    // vì bản tóm tắt có thể bị ghi vào lịch sử.
#pragma warning disable MAAI001 // Compaction còn gắn nhãn thử nghiệm: API có thể đổi ở bản MAF sau
    AIContextProviders = [new CompactionProvider(new SlidingWindowCompactionStrategy(CompactionTriggers.TurnsExceed(MaxTurnsToModel)))],
#pragma warning restore MAAI001
});

AgentSession session = await agent.CreateSessionAsync();
Console.WriteLine("ErpChat (MAF agent). Lệnh: /new /save [file] /load [file] /history /exit");

while (true)
{
    Console.Write("\nBạn: ");
    string? input = Console.ReadLine()?.Trim();
    if (input is null || input == "/exit") break;
    if (input.Length == 0) continue;

    // Mất mạng hay file hỏng chỉ làm hỏng lượt này, không làm chương trình thoát và mất hội thoại chưa lưu.
    try
    {
        if (input.StartsWith('/'))
        {
            await RunCommandAsync(input);
            continue;
        }

        Console.Write("Trợ lý: ");
        await foreach (AgentResponseUpdate update in agent.RunStreamingAsync(input, session))
            Console.Write(update.Text);
        Console.WriteLine();
    }
    catch (Exception ex)
    {
        Console.WriteLine($"\n(lỗi: {ex.GetType().Name}: {ex.Message})");
    }
}

async Task RunCommandAsync(string input)
{
    string[] parts = input.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
    string file = parts.Length > 1 ? parts[1] : "session.json";
    switch (parts[0])
    {
        case "/new":
            session = await agent.CreateSessionAsync();
            Console.WriteLine("(đã mở hội thoại mới)");
            break;
        case "/save":
            // Lưu CẢ session (không chỉ text): gồm lịch sử và state của các provider.
            // Ghi ra file tạm rồi đổi tên: tắt máy giữa chừng không làm hỏng bản lưu cũ.
            JsonElement state = await agent.SerializeSessionAsync(session);
            await File.WriteAllTextAsync(file + ".tmp", JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(file + ".tmp", file, overwrite: true);
            Console.WriteLine($"(đã lưu {file}, {new FileInfo(file).Length} byte)");
            break;
        case "/load":
            // Chỉ mở file do chính mình lưu: nội dung session được đưa thẳng cho mô hình.
            if (!File.Exists(file)) { Console.WriteLine($"(không thấy {file})"); break; }
            JsonElement saved = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(file));
            session = await agent.DeserializeSessionAsync(saved);
            Console.WriteLine($"(đã mở lại hội thoại từ {file})");
            break;
        case "/history":
            if (session.TryGetInMemoryChatHistory(out List<ChatMessage>? messages))
            {
                Console.WriteLine($"(lịch sử đang lưu: {messages!.Count} tin)");
                foreach (ChatMessage m in messages)
                    Console.WriteLine($"  {m.Role,-9} {Summary(m)}");
            }
            else Console.WriteLine("(chưa có lịch sử)");
            break;
        default:
            Console.WriteLine("(lệnh không hợp lệ)");
            break;
    }
}

static string Summary(ChatMessage m)
{
    string s = string.Join(" ", m.Contents.Select(c => c switch
    {
        TextContent t => t.Text,
        FunctionCallContent f => $"[gọi {f.Name}]",
        FunctionResultContent => "[kết quả tool]",
        _ => $"[{c.GetType().Name}]",
    })).ReplaceLineEndings(" ");
    return s.Length <= 70 ? s : s[..70] + "…";
}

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
