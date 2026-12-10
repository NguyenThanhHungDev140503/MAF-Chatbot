using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Security;

// Một chốt kiểm soát chạy TRƯỚC khi tool chạy. Order nhỏ = chạy trước (nằm ngoài cùng).
// Chốt có thể: trả kết quả ngay (ví dụ ToolSecurityError) mà không gọi next, hoặc gọi next rồi xử lý kết quả/lỗi.
public interface IToolGuard
{
    int Order { get; }
    ValueTask<object?> InvokeAsync(FunctionInvocationContext ctx, Func<ValueTask<object?>> next, CancellationToken ct);
}
