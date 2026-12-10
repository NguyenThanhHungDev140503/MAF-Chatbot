using System.Diagnostics;
using System.Runtime.CompilerServices;
using ErpChatbot.Agent.Security;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Services;

public class ErpAgentService : IErpAgentService
{
    private readonly AgentPipeline _pipeline;
    private readonly ApprovalGate _approvals;
    private readonly SessionStats _stats = new();

    private AIAgent _agent;
    private AgentSession? _session;

    public ErpAgentService(AgentPipeline pipeline, ApprovalGate approvals)
    {
        _pipeline = pipeline;
        _approvals = approvals;

        _agent = _pipeline.Build();
    }

    public async IAsyncEnumerable<AgentResponseEvent> RunStreamingAsync(
        string userPrompt,
        Func<AgentApprovalRequiredEvent, Task<bool>>? approvalHandler = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userPrompt))
        {
            yield break;
        }

        _session ??= await _agent.CreateSessionAsync(cancellationToken);

        long turnInputTokens = 0;
        long turnOutputTokens = 0;
        var turnSw = Stopwatch.StartNew();

        object currentInput = userPrompt;

        // Sống suốt cả lượt (kể cả các vòng duyệt): call ở stream này, result có thể tới ở stream sau.
        var calls = new Dictionary<string, (string Name, string Args, long StartTs)>();
        var approvalTurn = new ApprovalTurn();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var responseStream = currentInput switch
            {
                string text => _agent.RunStreamingAsync(text, _session, options: null, cancellationToken: cancellationToken),
                ChatMessage chatMsg => _agent.RunStreamingAsync([chatMsg], _session, options: null, cancellationToken: cancellationToken),
                _ => throw new InvalidOperationException($"Input type không được hỗ trợ: {currentInput.GetType()}")
            };

            List<ToolApprovalRequestContent> pendingApprovalRequests = [];

            await foreach (var update in responseStream.WithCancellation(cancellationToken))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    yield return new AgentTextChunkEvent(update.Text);
                }

                if (update.Contents != null)
                {
                    foreach (var content in update.Contents)
                    {
                        if (content is UsageContent usageContent && usageContent.Details != null)
                        {
                            turnInputTokens += usageContent.Details.InputTokenCount ?? 0;
                            turnOutputTokens += usageContent.Details.OutputTokenCount ?? 0;
                        }
                        else if (content is ToolApprovalRequestContent approvalReq)
                        {
                            pendingApprovalRequests.Add(approvalReq);
                        }
                        else if (content is FunctionCallContent fc)
                        {
                            calls[fc.CallId] = (fc.Name, SummarizeArgs(fc.Arguments), Stopwatch.GetTimestamp());
                        }
                        else if (content is FunctionResultContent fr && !approvalTurn.RejectedCallIds.Remove(fr.CallId))
                        {
                            var hasCall = calls.TryGetValue(fr.CallId, out var call);
                            // Tuyệt đối không dùng fr.Exception.Message / chuỗi Result của lỗi: có thể chứa SQL.
                            yield return new AgentToolExecutionEvent(
                                hasCall ? call.Name : "unknown_tool",
                                hasCall ? call.Args : "",
                                hasCall ? (long)Stopwatch.GetElapsedTime(call.StartTs).TotalMilliseconds : 0,
                                fr.Exception == null && fr.Result is not ToolSecurityError,
                                fr.Result is ToolSecurityError se ? se.Message : (fr.Exception != null ? ErrorSanitizerGuard.ToolFailedMessage : null));
                        }
                    }
                }
            }

            if (pendingApprovalRequests.Count == 0)
            {
                break;
            }

            List<AIContent> approvalResponses = [];
            await foreach (var approvalEvent in _approvals.ResolveAsync(pendingApprovalRequests, approvalTurn, approvalHandler, approvalResponses))
            {
                yield return approvalEvent;
            }

            currentInput = new ChatMessage(ChatRole.User, approvalResponses);
        }

        turnSw.Stop();
        _stats.RecordTurn(turnInputTokens, turnOutputTokens);
        yield return new AgentTurnCompletedEvent(turnInputTokens, turnOutputTokens, turnSw.ElapsedMilliseconds);
    }

    internal static string SummarizeArgs(IDictionary<string, object?>? args)
        => args == null || args.Count == 0 ? "" : string.Join(", ", args.Select(a => $"{a.Key}={a.Value}"));

    public async Task ResetSessionAsync()
    {
        _agent = _pipeline.Build();
        _session = await _agent.CreateSessionAsync();
    }

    public SessionStats GetStats() => _stats;
}
