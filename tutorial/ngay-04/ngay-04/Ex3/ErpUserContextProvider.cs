using Microsoft.Agents.AI;

sealed record ErpUser(string Login, string FullName, string Role, string Branch);

// AIContextProvider: cho mô hình BIẾT ai đang hỏi, chạy trước mỗi lần agent chạy.
// Người dùng lấy từ hệ thống đăng nhập (signedIn), KHÔNG lấy từ session: session có thể bị lưu lại rồi người khác mở.
// Đây chỉ là thông tin để trả lời cho hay. Phân quyền thật nằm trong tool (ErpTools).
sealed class ErpUserContextProvider(Func<ErpUser> signedIn) : AIContextProvider
{
    protected override ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
    {
        ErpUser user = signedIn();
        return new(new AIContext
        {
            Instructions = $"Người dùng hiện tại: {user.FullName} ({user.Role}, chi nhánh {user.Branch}). Hôm nay là {DateTime.Now:dd/MM/yyyy}.",
        });
    }
}
