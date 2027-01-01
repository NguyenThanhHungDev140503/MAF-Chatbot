using System.ClientModel;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

namespace ErpTools;

/// <summary>Tạo agent. Cấu hình mô hình bằng biến môi trường như Ngày 1 đến 4.</summary>
public static class ErpAssistant
{
    /// <summary>Ngày "hôm nay" của bài học. Cố định để khớp dữ liệu mẫu; bản thật dùng DateOnly.FromDateTime(DateTime.Now).</summary>
    public static DateOnly Today => DateOnly.Parse(Env("ERP_TODAY", "2026-12-27"));

    public static AIAgent Create(string userToken, IList<AITool>? tools = null) =>
        CreateChatClient().AsAIAgent(new ChatClientAgentOptions
        {
            Id = "tro-ly-erp",
            Name = "TroLyERP",
            ChatOptions = new ChatOptions
            {
                Temperature = 0,
                Instructions = $"""
                    Bạn là Trợ lý ERP. Trả lời tiếng Việt, ngắn gọn. Hôm nay là {Today:dd/MM/yyyy}.
                    - Câu hỏi về hàng hoá, đơn hàng, công nợ, doanh số: luôn gọi tool trước rồi mới trả lời. Không bao giờ tự bịa số.
                    - Truyền tên khách, tên hàng vào tool đúng như người dùng viết. Tool tự tìm ra mã.
                    - Làm theo trường "message" trong kết quả tool: hỏi lại, báo không tìm thấy, hoặc nêu khoảng ngày.
                    """,
                Tools = tools ?? new ErpToolset(ErpApiClient.ForUser(userToken), Today).All,
            },
        });

    public static IChatClient CreateChatClient()
    {
        string provider = Env("LLM_PROVIDER", "ollama");
        string model = Env("LLM_MODEL", "qwen2.5:7b");
        return provider switch
        {
            "ollama" => new OllamaApiClient(new HttpClient
            {
                BaseAddress = new Uri(Env("OLLAMA_ENDPOINT", "http://localhost:11434")),
                Timeout = TimeSpan.FromMinutes(10), // máy không có GPU có thể trả lời rất chậm
            }, model),
            "openai" => new OpenAIClient(
                            new ApiKeyCredential(Env("OPENAI_API_KEY", "ollama")),
                            new OpenAIClientOptions { Endpoint = new Uri(Env("OPENAI_ENDPOINT", "http://localhost:11434/v1")), NetworkTimeout = TimeSpan.FromMinutes(10) })
                        .GetChatClient(model).AsIChatClient(),
            _ => throw new InvalidOperationException($"LLM_PROVIDER không hợp lệ: {provider}")
        };
    }

    public static string Env(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
}
