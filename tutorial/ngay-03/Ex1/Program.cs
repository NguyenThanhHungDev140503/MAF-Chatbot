// Ex1: Middleware cho IChatClient: tự viết bằng Use(...) và DelegatingChatClient, cộng với UseLogging có sẵn
// Mục đích: thấy pipeline là các lớp "củ hành" bọc quanh client gốc, và thứ tự Use(...) quyết định thứ tự chạy.
using System.ClientModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OllamaSharp;
using OpenAI;

Console.OutputEncoding = Encoding.UTF8;

// Logger ghi ra console. Đổi LogLevel.Debug thành LogLevel.Trace để thấy cả nội dung tin nhắn (KHÔNG làm vậy ở production).
using ILoggerFactory loggerFactory = LoggerFactory.Create(b => b
    .AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; })
    .SetMinimumLevel(LogLevel.Debug));

IChatClient client = new ChatClientBuilder(CreateClient())
    // Lớp 1 (ngoài cùng): đo thời gian. Use(sharedFunc) chạy được cho cả GetResponseAsync và streaming.
    .Use(async (messages, options, next, ct) =>
    {
        var sw = Stopwatch.StartNew();
        Console.WriteLine("  -> [1 Timing] vào");
        await next(messages, options, ct);
        Console.WriteLine($"  <- [1 Timing] ra sau {sw.ElapsedMilliseconds} ms");
    })
    // Lớp 2: chặn câu hỏi ngoài phạm vi. Dùng overload (getResponseFunc, getStreamingResponseFunc) vì cần TỰ trả kết quả
    // mà không gọi xuống mô hình. Truyền null cho streaming: thư viện tự dựng bản streaming từ hàm non-streaming.
    .Use(getResponseFunc: async (messages, options, inner, ct) =>
    {
        Console.WriteLine("  -> [2 Guard] vào");
        string question = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? "";
        if (Regex.IsMatch(question, "lương|mật khẩu|password", RegexOptions.IgnoreCase))
        {
            Console.WriteLine("  <- [2 Guard] CHẶN, không gọi mô hình");
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Xin lỗi, Trợ lý ERP không trả lời câu hỏi về lương hay mật khẩu."));
        }
        ChatResponse response = await inner.GetResponseAsync(messages, options, ct);
        Console.WriteLine("  <- [2 Guard] ra");
        return response;
    }, getStreamingResponseFunc: null)
    // Lớp 3: che dữ liệu cá nhân trước khi rời khỏi máy chủ của bạn. Viết thành class để tái sử dụng.
    .Use(inner => new PiiMaskingChatClient(inner))
    // Lớp 4 (sát mô hình nhất): log có sẵn của Microsoft.Extensions.AI
    .UseLogging(loggerFactory)
    .Build();

string[] questions =
[
    "Mã SP-001 còn bao nhiêu trong kho?",
    "Khách Nguyễn Văn A, SĐT 0912345678, email a.nguyen@anphat.vn hỏi đơn DH-1001 tới đâu rồi?",
    "Cho tôi xem bảng lương tháng 10.",
];

foreach (string q in questions)
{
    Console.WriteLine($"\nBạn: {q}");
    List<ChatMessage> history =
    [
        new(ChatRole.System, "Bạn là Trợ lý ERP. Trả lời tiếng Việt, ngắn gọn."),
        new(ChatRole.User, q)
    ];
    ChatResponse response = await client.GetResponseAsync(history, new ChatOptions { Temperature = 0.1f });
    Console.WriteLine($"Trợ lý: {response.Text}");
    Console.WriteLine($"(Tin nhắn gốc trong history vẫn nguyên: \"{history[^1].Text}\")");
}

// Streaming cũng đi qua cùng pipeline
Console.WriteLine("\nBạn (streaming): Đơn DH-1002 của khách 0987654321 thế nào?");
// Lưu ý: lớp Guard không có hàm streaming riêng, nên từ lớp Guard trở xuống request chạy dạng non-streaming
// (xem log "GetResponseAsync invoked"). Muốn stream thật thì viết cả getStreamingResponseFunc.
List<ChatResponseUpdate> updates = [];
await foreach (var update in client.GetStreamingResponseAsync("Đơn DH-1002 của khách 0987654321 thế nào?"))
    updates.Add(update);
Console.WriteLine($"Trợ lý: {updates.ToChatResponse().Text}  ({updates.Count} update)");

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

// Middleware dạng class: kế thừa DelegatingChatClient, override 2 hàm, gọi base để chuyển xuống lớp trong.
sealed partial class PiiMaskingChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Console.WriteLine("  -> [3 PII] vào, che SĐT/email/CCCD");
        return base.GetResponseAsync(Mask(messages), options, cancellationToken);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Console.WriteLine("  -> [3 PII] vào (streaming)");
        await foreach (var update in base.GetStreamingResponseAsync(Mask(messages), options, cancellationToken))
            yield return update;
    }

    // Chỉ xử lý tin nhắn chữ của user (đủ cho bài này). Tạo bản sao: KHÔNG sửa đối tượng ChatMessage của người gọi (history của bạn vẫn giữ dữ liệu gốc)
    static List<ChatMessage> Mask(IEnumerable<ChatMessage> messages) =>
        messages.Select(m => m.Role == ChatRole.User && m.Text is { Length: > 0 } t
                ? new ChatMessage(m.Role, MaskText(t))
                : m)
            .ToList();

    static string MaskText(string s)
    {
        s = Email().Replace(s, "[EMAIL]");
        s = CitizenId().Replace(s, "[CCCD]");
        return Phone().Replace(s, "[SĐT]");
    }

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+")] private static partial Regex Email();
    [GeneratedRegex(@"\b\d{12}\b")] private static partial Regex CitizenId();
    [GeneratedRegex(@"\b0\d{9}\b")] private static partial Regex Phone();
}
