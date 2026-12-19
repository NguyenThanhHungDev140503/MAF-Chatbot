// Ex3: Tự viết ChatHistoryProvider (lưu lịch sử ra "kho" ngoài) + AIContextProvider (bơm ngữ cảnh người dùng ERP)
// Mục đích:
//  - Lịch sử nằm ở kho riêng (ở đây là file JSON, thực tế là bảng SQL). Session chỉ giữ conversationId.
//    Kho giữ lịch sử ĐẦY ĐỦ; chiến lược compaction có sẵn của MAF rút gọn phần gửi cho mô hình.
//  - Một agent dùng chung cho nhiều người: người dùng lấy từ hệ thống đăng nhập ở MỖI lượt, quyền được chặn trong tool.
// Chạy kiểm tra an toàn không cần Ollama: dotnet run -- --self-check
// File: FileChatHistoryProvider.cs, ErpUserContextProvider.cs, ErpTools.cs, SelfCheck.cs
using System.ClientModel;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

if (args is ["--self-check"]) return await SelfCheck.RunAsync();

string historyFolder = Path.Combine(AppContext.BaseDirectory, "chat-history");
var hung = new ErpUser("hung", "Nguyễn Thanh Hùng", "Thủ kho", "HN");
var lan = new ErpUser("lan", "Trần Thị Lan", "Nhân viên kinh doanh", "HCM");

// Người đang đăng nhập. Ở web app: đọc từ JWT/claims của TỪNG request.
ErpUser currentUser = hung;
Func<ErpUser> signedIn = () => currentUser;

// Chỉ gửi 5 lượt gần nhất cho mô hình, cắt theo lượt nên không bao giờ tách lời gọi tool khỏi kết quả.
// Dùng chiến lược compaction có sẵn của MAF qua AsChatReducer(). Không dùng CompactionProvider ở bài này
// vì nó chép tin nhắn vào session, mà ta muốn session chỉ giữ conversationId.
#pragma warning disable MAAI001 // Compaction còn gắn nhãn thử nghiệm: API có thể đổi ở bản MAF sau
IChatReducer lastTurns = new SlidingWindowCompactionStrategy(CompactionTriggers.TurnsExceed(5)).AsChatReducer();
#pragma warning restore MAAI001

// Tạo agent trong một hàm: phần 2 sẽ tạo agent MỚI để giả lập khởi động lại tiến trình
AIAgent CreateAgent() => CreateClient().AsAIAgent(new ChatClientAgentOptions
{
    Id = "tro-ly-erp",
    Name = "TroLyERP",
    ChatOptions = new ChatOptions
    {
        Instructions = "Bạn là Trợ lý ERP. Trả lời tiếng Việt, ngắn gọn. Luôn dùng tool để lấy số liệu.",
        Tools = [AIFunctionFactory.Create(new ErpTools(signedIn).GetStock, name: "get_stock")],
    },
    ChatHistoryProvider = new FileChatHistoryProvider(historyFolder, signedIn, lastTurns),
    AIContextProviders = [new ErpUserContextProvider(signedIn)],
});

// ---- Phần 1: người dùng Hùng hỏi 2 câu, rồi lưu session ----
Section("1. Hùng (kho Hà Nội) hỏi, rồi lưu session");
AIAgent agent = CreateAgent();
AgentSession session = await agent.CreateSessionAsync();

await Ask(agent, session, "SP-002 còn bao nhiêu?");
await Ask(agent, session, "Tôi là ai?");

string savedJson = (await agent.SerializeSessionAsync(session)).GetRawText();
Console.WriteLine($"\nSession sau khi serialize ({savedJson.Length} byte, KHÔNG chứa lịch sử):\n{savedJson}");

// ---- Phần 2: "khởi động lại": agent mới, mở lại session từ chuỗi đã lưu ----
Section("2. Khởi động lại, mở lại session của Hùng");
AIAgent agentAfterRestart = CreateAgent();
AgentSession resumed = await agentAfterRestart.DeserializeSessionAsync(JsonSerializer.Deserialize<JsonElement>(savedJson));
await Ask(agentAfterRestart, resumed, "Câu trước tôi vừa hỏi gì?");

// ---- Phần 3: người dùng khác, cùng agent, session khác ----
Section("3. Lan (kinh doanh HCM) dùng cùng agent");
currentUser = lan;
AgentSession lanSession = await agentAfterRestart.CreateSessionAsync();
await Ask(agentAfterRestart, lanSession, "Tôi là ai?");
await Ask(agentAfterRestart, lanSession, "SP-002 còn bao nhiêu?"); // SP-002 chỉ có ở kho HN

// ---- Phần 4: Lan cầm session đã lưu của Hùng ----
Section("4. Lan thử mở hội thoại của Hùng");
AgentSession stolen = await agentAfterRestart.DeserializeSessionAsync(JsonSerializer.Deserialize<JsonElement>(savedJson));
try
{
    await Ask(agentAfterRestart, stolen, "Nãy giờ nói gì?");
}
catch (UnauthorizedAccessException ex)
{
    Console.WriteLine($"Đã chặn: {ex.Message}");
}

return 0;

static async Task Ask(AIAgent agent, AgentSession session, string question)
{
    Console.WriteLine($"Bạn: {question}");
    Console.WriteLine($"Trợ lý: {await agent.RunAsync(question, session)}");
}

static void Section(string title) => Console.WriteLine($"\n===== {title} =====");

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
