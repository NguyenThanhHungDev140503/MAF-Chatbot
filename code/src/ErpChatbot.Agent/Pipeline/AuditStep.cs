using System.Diagnostics;
using System.Runtime.CompilerServices;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Agent.Pipeline;

public sealed class AuditStep(
    IAuditSink sink,
    IUserContext user,
    IOptions<AuditOptions> options,
    ILogger<AuditStep>? logger = null) : IAgentStep
{
    public int Order => 100;

    public AIAgentBuilder Apply(AIAgentBuilder builder) =>
        builder.Use(RunAsync, RunStreamingAsync);

    // Tách run và stream: sharedFunc không biết đang chạy kiểu nào.
    private async Task<AgentResponse> RunAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession session,
        AgentRunOptions opts,
        AIAgent inner,
        CancellationToken ct)
    {
        var msgs = messages.ToList();
        var sw = Stopwatch.StartNew();
        var success = false;
        try
        {
            var response = await inner.RunAsync(msgs, session, opts, ct);
            success = true;
            return response;
        }
        finally
        {
            Record("run", sw.ElapsedMilliseconds, success, msgs);
        }
    }

    // Trả từng update ngay khi tới; chỉ ghi sổ khi stream kết thúc (hoặc bị hủy/lỗi).
    private async IAsyncEnumerable<AgentResponseUpdate> RunStreamingAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession session,
        AgentRunOptions opts,
        AIAgent inner,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var msgs = messages.ToList();
        var sw = Stopwatch.StartNew();
        var success = false;
        try
        {
            await foreach (var update in inner.RunStreamingAsync(msgs, session, opts, ct))
            {
                yield return update;
            }
            success = true;
        }
        finally
        {
            Record("stream", sw.ElapsedMilliseconds, success, msgs);
        }
    }

    private void Record(string operation, long durationMs, bool success, IEnumerable<ChatMessage> messages)
    {
        try
        {
            var prompt = options.Value.IncludePrompt
                ? messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text
                : null;
            sink.Record(new AuditEntry(
                DateTimeOffset.UtcNow,
                user.CurrentUser.Username,
                operation,
                durationMs,
                success,
                prompt));
        }
        // shortcut: lỗi ghi audit bị nuốt, chưa có cảnh báo cho người vận hành; nâng cấp khi audit trở thành bắt buộc pháp lý
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Không ghi được audit cho lượt '{Operation}'.", operation);
        }
    }
}
