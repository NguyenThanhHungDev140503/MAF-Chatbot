using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Agent.Services;

// Trạng thái duyệt của MỘT lượt chat, sống qua nhiều vòng duyệt.
public sealed class ApprovalTurn
{
    public int ApprovedQuantity { get; set; }

    // Call bị từ chối: framework vẫn phát FunctionResultContent "rejected", không được báo là thực thi.
    public HashSet<string> RejectedCallIds { get; } = [];
}

// Trả lời yêu cầu duyệt của framework: kiểm quyền → hỏi luật của tool → hỏi người dùng nếu cần.
public sealed class ApprovalGate(ToolCatalog catalog, IUserContext userContext, IOptions<ErpOptions> erpOptions)
{
    private readonly ErpOptions _options = erpOptions.Value;

    // Phát sự kiện cho giao diện ngay khi có; câu trả lời cho framework được thêm vào `responses`.
    public async IAsyncEnumerable<AgentResponseEvent> ResolveAsync(
        IReadOnlyList<ToolApprovalRequestContent> requests,
        ApprovalTurn turn,
        Func<AgentApprovalRequiredEvent, Task<bool>>? approvalHandler,
        List<AIContent> responses)
    {
        foreach (var req in requests)
        {
            var toolCall = req.ToolCall as FunctionCallContent;
            string toolName = toolCall?.Name ?? "unknown_tool";
            var argsDict = toolCall?.Arguments?.ToDictionary(k => k.Key, v => (object?)v.Value)
                           ?? new Dictionary<string, object?>();

            // shortcut: đọc cứng tham số "quantity" để cộng dồn số lượng đã duyệt trong lượt; tổng quát hóa khi có tool ghi thứ hai khác kiểu.
            int requestedQty = 0;
            if (argsDict.TryGetValue("quantity", out var qObj) && int.TryParse(qObj?.ToString(), out int qVal))
            {
                requestedQty = qVal;
            }

            bool approved;
            string? rejectReason = null;

            // 1. Kiểm tra RBAC trước: thiếu quyền (hoặc tool chưa đăng ký quyền) thì từ chối ngay, KHÔNG hỏi duyệt!
            var tool = catalog.Find(toolName);
            var permission = tool?.Permission;
            string argsSummary = ErpAgentService.SummarizeArgs(argsDict);
            if (permission is null || !userContext.HasPermission(permission))
            {
                approved = false;
                rejectReason = $"Tài khoản hiện tại không có quyền thực hiện '{toolName}'.";
                yield return new AgentToolExecutionEvent(
                    toolName,
                    argsSummary,
                    0,
                    false,
                    $"Từ chối: Tài khoản '{userContext.CurrentUser.Username}' không có quyền '{permission ?? "(chưa đăng ký)"}'.");
            }
            else
            {
                // 2. Luật duyệt do chính tool khai báo. ToolCatalog chỉ bọc ApprovalRequiredAIFunction khi tool khai báo Approval,
                //    nên nhánh mặc định "Ask" bên dưới chỉ là phòng thủ thêm; test WriteTools_MustDeclareApproval giữ tool ghi không quên khai báo.
                var decision = tool?.Approval?.Invoke(
                                   new ApprovalContext(toolName, argsDict, turn.ApprovedQuantity, _options.AutoApproveQuantityThreshold))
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
                        turn.ApprovedQuantity += requestedQty;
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
                    turn.ApprovedQuantity += requestedQty;
                }
            }

            if (!approved && toolCall != null)
            {
                turn.RejectedCallIds.Add(toolCall.CallId);
            }

            responses.Add(req.CreateResponse(approved, rejectReason));
        }
    }
}
