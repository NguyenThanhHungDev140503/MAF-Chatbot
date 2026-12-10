using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Security;

// Ghép các IToolGuard (theo Order tăng dần) thành MỘT hàm để gắn vào FunctionInvokingChatClient.FunctionInvoker,
// nơi framework chỉ cho gắn một hàm. Sau chốt cuối cùng mới tới tool thật.
public static class ToolGuardChain
{
    public static Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> Create(IEnumerable<IToolGuard> guards)
    {
        var ordered = guards.OrderBy(g => g.Order).ToArray();

        // Fail-Secure: quên đăng ký PermissionGuard sẽ làm mọi tool chạy không cần quyền, nên báo lỗi ngay lúc lắp.
        if (!ordered.Any(g => g is PermissionGuard))
        {
            throw new InvalidOperationException("Thiếu PermissionGuard trong chuỗi chốt kiểm soát tool.");
        }

        return (ctx, ct) =>
        {
            ValueTask<object?> Run(int i) => i < ordered.Length
                ? ordered[i].InvokeAsync(ctx, () => Run(i + 1), ct)
                : ctx.Function.InvokeAsync(ctx.Arguments, ct);

            return Run(0);
        };
    }
}
