namespace ErpChatbot.Core.Models;

public class LlmOptions
{
    public const string SectionName = "Llm";

    public string Provider { get; set; } = "ollama";
    public string Model { get; set; } = "llama3.2";
    public float Temperature { get; set; } = 0.2f;
    public int MaxOutputTokens { get; set; } = 500;
    // 0 = tắt thử lại; model mạnh hơn thì 1-2.
    public int StructuredOutputRetries { get; set; } = 0;
    public OllamaOptions Ollama { get; set; } = new();
}

public class OllamaOptions
{
    public string Endpoint { get; set; } = "http://localhost:11434";

    // Cloudflare Access service token; để trống khi gọi Ollama trực tiếp không qua Access.
    public string? AccessClientId { get; set; }
    public string? AccessClientSecret { get; set; }
}
