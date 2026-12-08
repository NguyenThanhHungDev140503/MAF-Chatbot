using System.Text.Json;
using ErpChatbot.Core.Models;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Agent.Services;

// Mỗi lần gọi dùng session riêng; lỗi được trả về dạng kết quả, không ném ra ngoài.
public sealed class StructuredOutputGuard(IOptions<LlmOptions> llm, ILogger<StructuredOutputGuard>? logger = null)
{
    public async Task<StructuredResult<T>> RunAsync<T>(
        AIAgent agent,
        string prompt,
        Func<T, string?> validator,
        CancellationToken ct = default)
    {
        var session = await agent.CreateSessionAsync(ct);
        var maxAttempts = llm.Value.StructuredOutputRetries + 1;
        var message = prompt;
        string? error = null;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (attempt > 1)
            {
                message = $"Kết quả trước không hợp lệ: {error}. Trả lại đúng JSON theo khuôn đã cho.";
            }

            (T? value, error) = await TryOnceAsync(agent, session, message, validator, ct);
            if (error is null && value is not null)
            {
                return new StructuredResult<T>(value, null, attempt);
            }
        }

        return new StructuredResult<T>(default, error, maxAttempts);
    }

    private async Task<(T? Value, string? Error)> TryOnceAsync<T>(
        AIAgent agent,
        AgentSession session,
        string message,
        Func<T, string?> validator,
        CancellationToken ct)
    {
        T? value;
        try
        {
            var response = await agent.RunAsync<T>(message, session, serializerOptions: null, options: null, ct);
            value = response.Result;
        }
        catch (JsonException ex)
        {
            // Message của JsonException chỉ nói về đường dẫn/vị trí trong JSON, không chứa dữ liệu nghiệp vụ.
            return (default, "Không đọc được JSON đúng khuôn: " + ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Lỗi khác (phản hồi không có JSON, tool hỏng...): chi tiết chỉ vào log; model và nơi gọi chỉ nhận câu chung
            // để không rò thông tin nội bộ, và guard giữ lời hứa "trả kết quả, không ném".
            logger?.LogWarning(ex, "Agent không trả được kết quả có cấu trúc.");
            return (default, "Phản hồi không phải JSON hợp lệ.");
        }

        if (value is null)
        {
            return (default, "Không đọc được JSON đúng khuôn: phản hồi rỗng.");
        }

        var validationError = validator(value);
        return validationError is null ? (value, null) : (default, validationError);
    }
}
