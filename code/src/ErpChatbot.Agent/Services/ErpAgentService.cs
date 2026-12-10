using System.Diagnostics;
using System.Runtime.CompilerServices;
using ErpChatbot.Agent.Security;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Agent.Services;

public class ErpAgentService : IErpAgentService
{
    private readonly AgentPipeline _pipeline;
    private readonly ToolCatalog _catalog;
    private readonly IUserContext _userContext;
    private readonly ErpOptions _options;
    private readonly SessionStats _stats = new();

    private AIAgent _agent;
    private AgentSession? _session;

    public ErpAgentService(
        AgentPipeline pipeline,
        ToolCatalog catalog,
        IUserContext userContext,
        IOptions<ErpOptions> erpOptions)
    {
        _pipeline = pipeline;
        _catalog = catalog;
        _userContext = userContext;
        _options = erpOptions.Value;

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
        int turnCumulativePrQuantity = 0;
        var turnSw = Stopwatch.StartNew();

        object currentInput = userPrompt;

        // Sống suốt cả lượt (kể cả các vòng duyệt): call ở stream này, result có thể tới ở stream sau.
        var calls = new Dictionary<string, (string Name, string Args, long StartTs)>();
        // Call bị từ chối ở bước duyệt: framework vẫn phát FunctionResultContent "rejected", không được báo là thực thi.
        var skipResultCallIds = new HashSet<string>();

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
                        else if (content is FunctionResultContent fr && !skipResultCallIds.Remove(fr.CallId))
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

            // Xử lý các yêu cầu phê duyệt
            List<AIContent> approvalResponses = [];
            foreach (var req in pendingApprovalRequests)
            {
                var toolCall = req.ToolCall as FunctionCallContent;
                string toolName = toolCall?.Name ?? "unknown_tool";
                var argsDict = toolCall?.Arguments?.ToDictionary(k => k.Key, v => (object?)v.Value) 
                               ?? new Dictionary<string, object?>();

                // shortcut: service vẫn đọc tham số "quantity" để cộng dồn số lượng đã duyệt trong lượt; tổng quát hóa khi có tool ghi thứ hai khác kiểu.
                int requestedQty = 0;
                if (argsDict.TryGetValue("quantity", out var qObj) && int.TryParse(qObj?.ToString(), out int qVal))
                {
                    requestedQty = qVal;
                }

                bool approved;
                string? rejectReason = null;

                // 1. Kiểm tra RBAC trước: thiếu quyền (hoặc tool chưa đăng ký quyền) thì từ chối ngay, KHÔNG hỏi duyệt!
                var tool = _catalog.Find(toolName);
                var permission = tool?.Permission;
                string argsSummary = SummarizeArgs(argsDict);
                if (permission is null || !_userContext.HasPermission(permission))
                {
                    approved = false;
                    rejectReason = $"Tài khoản hiện tại không có quyền thực hiện '{toolName}'.";
                    yield return new AgentToolExecutionEvent(
                        toolName,
                        argsSummary,
                        0,
                        false,
                        $"Từ chối: Tài khoản '{_userContext.CurrentUser.Username}' không có quyền '{permission ?? "(chưa đăng ký)"}'.");
                }
                else
                {
                    // 2. Luật duyệt do chính tool khai báo. ToolCatalog chỉ bọc ApprovalRequiredAIFunction khi tool khai báo Approval,
                    //    nên nhánh mặc định "Ask" bên dưới chỉ là phòng thủ thêm; test WriteTools_MustDeclareApproval giữ tool ghi không quên khai báo.
                    var decision = tool?.Approval?.Invoke(
                                       new ApprovalContext(toolName, argsDict, turnCumulativePrQuantity, _options.AutoApproveQuantityThreshold))
                                   ?? new ApprovalDecision.Ask($"Yêu cầu phê duyệt thực thi '{toolName}'");

                    if (decision is ApprovalDecision.Deny deny)
                    {
                        approved = false;
                        rejectReason = deny.Reason;
                        yield return new AgentToolExecutionEvent(toolName, argsSummary, 0, false, "Từ chối: " + deny.Reason);
                    }
                    else if (decision is ApprovalDecision.Ask ask)
                    {
                        var approvalEvent = new AgentApprovalRequiredEvent(toolName, argsDict, ask.Message);
                        yield return approvalEvent;

                        // Mặc định từ chối an toàn nếu approvalHandler == null
                        approved = approvalHandler != null && await approvalHandler(approvalEvent);
                        if (approved)
                        {
                            turnCumulativePrQuantity += requestedQty;
                        }
                        else
                        {
                            // Nói rõ ai từ chối để model 3B không bịa "trưởng phòng không duyệt".
                            rejectReason = "Người dùng đã tự từ chối thao tác này. Không phải do trưởng phòng hay người khác.";
                        }
                    }
                    else
                    {
                        // Auto: luật của tool cho phép tự duyệt.
                        approved = true;
                        turnCumulativePrQuantity += requestedQty;
                    }
                }

                if (!approved && toolCall != null)
                {
                    skipResultCallIds.Add(toolCall.CallId);
                }

                approvalResponses.Add(req.CreateResponse(approved, rejectReason));
            }

            currentInput = new ChatMessage(ChatRole.User, approvalResponses);
        }

        turnSw.Stop();
        _stats.RecordTurn(turnInputTokens, turnOutputTokens);
        yield return new AgentTurnCompletedEvent(turnInputTokens, turnOutputTokens, turnSw.ElapsedMilliseconds);
    }

    private static string SummarizeArgs(IDictionary<string, object?>? args)
        => args == null || args.Count == 0 ? "" : string.Join(", ", args.Select(a => $"{a.Key}={a.Value}"));

    public async Task ResetSessionAsync()
    {
        _agent = _pipeline.Build();
        _session = await _agent.CreateSessionAsync();
    }

    public SessionStats GetStats() => _stats;
}
