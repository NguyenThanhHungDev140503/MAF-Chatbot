using ErpChatbot.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ErpChatbot.Agent.Security;

// Chốt trong cùng: đổi lỗi ERP thành kết quả đọc được, để model trả lời tiếp thay vì làm hỏng cả lượt chat.
public sealed class ErpFailureGuard(ILogger<ErpFailureGuard>? logger = null) : IToolGuard
{
    public int Order => 400;

    public async ValueTask<object?> InvokeAsync(FunctionInvocationContext ctx, Func<ValueTask<object?>> next, CancellationToken ct)
    {
        try
        {
            return await next();
        }
        catch (ErpException ex)
        {
            logger?.LogError(ex, "ERP lỗi khi chạy tool {Tool}", ctx.Function.Name);
            return new ToolSecurityError(ex.Failure.ToString(), MessageFor(ex.Failure));
        }
    }

    public static string MessageFor(ErpFailure failure) => failure switch
    {
        ErpFailure.SessionExpired => "Phiên đăng nhập ERP đã hết hạn. Đề nghị người dùng đăng nhập lại, không đoán số liệu.",
        ErpFailure.Forbidden => "Người dùng không có quyền xem dữ liệu này trong ERP. Nói đúng như vậy, không đoán số liệu.",
        _ => "ERP đang không phản hồi. Đề nghị người dùng thử lại sau, không đoán số liệu.",
    };
}
