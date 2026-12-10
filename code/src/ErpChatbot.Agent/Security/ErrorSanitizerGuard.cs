using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ErpChatbot.Agent.Security;

// Chốt trong cùng (Order lớn nhất): bọc lúc tool chạy. Lỗi gốc (có thể chứa SQL) chỉ ghi log, bên ngoài nhận câu chung.
public sealed class ErrorSanitizerGuard(ILogger<ErrorSanitizerGuard>? logger = null) : IToolGuard
{
    // Thông điệp an toàn đưa vào event; chi tiết exception (có thể chứa SQL) chỉ ghi log.
    public const string ToolFailedMessage = "Tool gặp lỗi khi thực thi.";

    public int Order => 300;

    public async ValueTask<object?> InvokeAsync(FunctionInvocationContext ctx, Func<ValueTask<object?>> next, CancellationToken ct)
    {
        try
        {
            return await next();
        }
        // Hủy (Ctrl+C) không phải lỗi tool: để OperationCanceledException đi thẳng lên, không làm sạch, không log lỗi.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex, "Tool {Tool} lỗi khi thực thi", ctx.Function.Name);
            // Ném lại một lỗi đã làm sạch. Nếu ném lại nguyên văn, lớp OpenTelemetry sẽ ghi Message vào
            // StatusDescription của span và gửi ra collector.
            throw new InvalidOperationException(ToolFailedMessage);
        }
    }
}
