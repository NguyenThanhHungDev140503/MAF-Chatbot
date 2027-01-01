using ErpChatbot.Core.Interfaces;
using Microsoft.Agents.AI;

namespace ErpChatbot.Agent.Context;

// Cho model biết ai đang hỏi, đọc lại ở MỖI lượt từ hệ thống đăng nhập (không lấy từ session đã lưu).
// Chỉ là thông tin để trả lời cho đúng ngữ cảnh. Phân quyền thật nằm ở PermissionGuard.
public sealed class ErpUserContextProvider(IUserContext userContext, BusinessClock clock) : AIContextProvider
{
    protected override ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
    {
        var user = userContext.CurrentUser;
        var roles = string.Join(", ", user.Roles.Select(r => r.Description));
        return new(new AIContext
        {
            Instructions = $"Người dùng hiện tại: {user.FullName} ({roles}). Hôm nay là {clock.Today:dd/MM/yyyy}.",
        });
    }
}
