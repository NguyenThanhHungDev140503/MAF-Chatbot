// Ex2: OpenTelemetry cho chatbot ERP: mỗi lần gọi mô hình và mỗi lần chạy tool thành một span
// Mục đích: biết một câu hỏi tốn mấy lần gọi mô hình, bao nhiêu token, tool nào chậm. Đây là nền cho Langfuse/Aspire sau này.
using System.ClientModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

Console.OutputEncoding = Encoding.UTF8;

const string SourceName = "ErpChatbot"; // tên nguồn telemetry: UseOpenTelemetry(sourceName) và AddSource(...) phải KHỚP nhau
var appSource = new ActivitySource(SourceName); // để tự mở span "cha" cho mỗi câu hỏi

// 1. Cấu hình OpenTelemetry SDK: thu span của SourceName, in gọn ra console; nếu có OTEL_EXPORTER_OTLP_ENDPOINT thì gửi OTLP
//    (Aspire Dashboard, Jaeger, Langfuse... đều nhận OTLP).
var tracing = Sdk.CreateTracerProviderBuilder()
    .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("erp-chatbot"))
    .AddSource(SourceName)
    .AddProcessor(new OneLineSpanPrinter());
if (Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT") is { Length: > 0 })
    tracing.AddOtlpExporter(); // đọc endpoint/headers từ biến môi trường OTEL_EXPORTER_OTLP_*
if (Environment.GetEnvironmentVariable("OTEL_CONSOLE_FULL") == "1")
    tracing.AddConsoleExporter(); // in đầy đủ mọi thuộc tính của span (rất dài)
using TracerProvider tracerProvider = tracing.Build();

// 2. Pipeline: UseFunctionInvocation ở NGOÀI, UseOpenTelemetry ở TRONG.
//    Nhờ vậy mỗi vòng gọi mô hình là một span "chat", và mỗi lần chạy tool là một span "execute_tool".
bool sensitive = Environment.GetEnvironmentVariable("OTEL_SENSITIVE") == "1";
IChatClient client = new ChatClientBuilder(CreateClient())
    .UseFunctionInvocation()
    .UseOpenTelemetry(sourceName: SourceName, configure: o => o.EnableSensitiveData = sensitive) // mặc định false: không ghi nội dung chat
    .Build();

var options = new ChatOptions
{
    Temperature = 0.1f,
    Tools =
    [
        AIFunctionFactory.Create(Erp.GetStock, name: "get_stock"),
        AIFunctionFactory.Create(Erp.GetOrderStatus, name: "get_order_status"),
    ]
};

string[] questions =
[
    "Chào bạn",
    "So sánh tồn kho SP-001 và SP-002 giúp tôi.",
    "Đơn DH-1001 tới đâu rồi?",
];

foreach (string q in questions)
{
    // Span cha cho cả câu hỏi: các span chat/execute_tool bên trong tự gắn làm con
    using Activity? turn = appSource.StartActivity("erp_question");
    turn?.SetTag("erp.user", "hung@congty.vn"); // ví dụ: gắn người hỏi, phòng ban... để lọc trace về sau

    Console.WriteLine($"\nBạn: {q}");
    ChatResponse response = await client.GetResponseAsync(
    [
        new(ChatRole.System, "Bạn là Trợ lý ERP. Trả lời tiếng Việt, ngắn gọn. Chỉ dùng số liệu lấy từ tool."),
        new(ChatRole.User, q)
    ], options);
    Console.WriteLine($"Trợ lý: {response.Text}");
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

// In mỗi span thành 1 dòng khi nó kết thúc, thụt lề theo cha-con. Chỉ để học; thực tế dùng exporter.
sealed class OneLineSpanPrinter : BaseProcessor<Activity>
{
    public override void OnEnd(Activity a)
    {
        int depth = 0;
        for (Activity? p = a.Parent; p is not null; p = p.Parent) depth++;
        string[] keys =
        [
            "gen_ai.request.model", "gen_ai.usage.input_tokens", "gen_ai.usage.output_tokens",
            "gen_ai.tool.name", "gen_ai.response.finish_reasons", "gen_ai.tool.call.arguments", "erp.user"
        ];
        string tags = string.Join(" ", a.TagObjects.Where(t => keys.Contains(t.Key)).Select(t => $"{t.Key.Replace("gen_ai.", "")}={Format(t.Value)}"));
        Console.WriteLine($"   [span]{new string(' ', depth * 2)} {a.DisplayName,-24} {a.Duration.TotalMilliseconds,6:F0} ms  {tags}");
    }

    static string? Format(object? v) =>
        v is IEnumerable<string> list ? string.Join(",", list) : v?.ToString()?.ReplaceLineEndings("").Replace("  ", "");
}

static class Erp
{
    [Description("Tra số lượng tồn kho hiện tại của một mã sản phẩm.")]
    public static async Task<object> GetStock([Description("Mã sản phẩm, dạng SP-xxx")] string productCode)
    {
        await Task.Delay(120); // giả lập gọi API ERP chậm để thấy trên span
        return productCode.ToUpperInvariant() switch
        {
            "SP-001" => new { productCode = "SP-001", productName = "Bàn phím cơ K87", quantity = 124 },
            "SP-002" => new { productCode = "SP-002", productName = "Chuột không dây M3", quantity = 8 },
            _ => new { productCode, productName = "(không tìm thấy)", quantity = 0 }
        };
    }

    [Description("Xem trạng thái và ngày giao dự kiến của một đơn bán hàng.")]
    public static object GetOrderStatus([Description("Mã đơn hàng, dạng DH-xxxx")] string orderCode) =>
        new { orderCode, status = "Đang giao", eta = "2026-10-27" };
}
