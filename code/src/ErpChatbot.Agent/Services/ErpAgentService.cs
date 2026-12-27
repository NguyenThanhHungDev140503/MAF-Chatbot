using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ErpChatbot.Agent.Security;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ErpChatbot.Agent.Services;

public class ErpAgentService : IErpAgentService
{
    private readonly AgentPipeline _pipeline;
    private readonly ApprovalGate _approvals;
    private readonly IConversationStore _conversations;
    private readonly IUserContext _userContext;
    private readonly SessionStats _stats = new();

    private AIAgent _agent;
    private Conversation? _conversation;
    private readonly ILogger<ErpAgentService>? _logger;

    public ErpAgentService(AgentPipeline pipeline, ApprovalGate approvals, IConversationStore conversations, IUserContext userContext,
        ILogger<ErpAgentService>? logger = null)
    {
        _logger = logger;
        _pipeline = pipeline;
        _approvals = approvals;
        _conversations = conversations;
        _userContext = userContext;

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

        _conversation ??= new Conversation(_agent, await _agent.CreateSessionAsync(cancellationToken), CurrentOwner, Guid.NewGuid().ToString("N"));
        var conversation = _conversation;
        if (conversation.Owner != CurrentOwner)
        {
            throw new InvalidOperationException("Đã đổi người dùng: hãy bắt đầu hội thoại mới trước khi hỏi tiếp.");
        }

        conversation.NameAfter(userPrompt);
        var session = conversation.Session;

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
                string text => _agent.RunStreamingAsync(text, session, options: null, cancellationToken: cancellationToken),
                ChatMessage chatMsg => _agent.RunStreamingAsync([chatMsg], session, options: null, cancellationToken: cancellationToken),
                _ => throw new InvalidOperationException($"Input type không được hỗ trợ: {currentInput.GetType()}")
            };

            List<ToolApprovalRequestContent> pendingApprovalRequests = [];

            var seenResults = new Dictionary<string, FunctionResultContent>();
            var finished = false;
            try
            {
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
                            if (content is FunctionResultContent seen)
                            {
                                seenResults[seen.CallId] = seen;
                            }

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

                finished = true;
            }
            finally
            {
                // Ctrl+C, mất mạng, hoặc người gọi ngừng đọc stream đều đi qua đây.
                if (!finished && currentInput is ChatMessage approvalAnswers)
                {
                    conversation.RecordInterruptedApproval(approvalAnswers, seenResults);
                    await TrySaveAsync(conversation);   // không ném lỗi, để không che lỗi gốc
                }
            }

            // Vòng chạy xong là lúc MAF đổi lịch sử: lưu ngay.
            if (!await TrySaveAsync(conversation))
            {
                yield return new ConversationNotSavedEvent();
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

    public Task ResetSessionAsync()
    {
        _agent = _pipeline.Build();
        _conversation = null;   // hội thoại mới được tạo ở lượt chat đầu tiên
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ConversationSummary>> ListConversationsAsync(CancellationToken cancellationToken = default) =>
        _conversations.ListAsync(CurrentOwner, cancellationToken);

    public async Task<bool> OpenConversationAsync(string id, CancellationToken cancellationToken = default)
    {
        var owner = CurrentOwner;
        var saved = await _conversations.LoadAsync(owner, id, cancellationToken);
        if (saved is null)
        {
            return false;
        }

        using var document = JsonDocument.Parse(saved.State);
        var session = await _agent.DeserializeSessionAsync(document.RootElement, cancellationToken: cancellationToken);
        _conversation = new Conversation(_agent, session, owner, id, saved.Title);
        return true;
    }

    public IReadOnlyList<HistoryEntry> GetHistory() =>
        _conversation is { } conversation && conversation.Owner == CurrentOwner ? conversation.History : [];

    public SessionStats GetStats() => _stats;

    // Không dùng CancellationToken của lượt: bấm Ctrl+C không được làm hỏng việc lưu. Lỗi lưu không làm mất câu trả lời.
    private async Task<bool> TrySaveAsync(Conversation conversation)
    {
        try
        {
            await conversation.SaveAsync(_conversations, CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Không lưu được hội thoại");
            return false;
        }
    }

    private string CurrentOwner => _userContext.CurrentUser.Username;
}
