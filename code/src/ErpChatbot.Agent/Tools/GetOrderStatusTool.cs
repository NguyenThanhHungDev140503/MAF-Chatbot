using System.ComponentModel;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class GetOrderStatusTool(IErpDataService erp) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Xem trạng thái và ngày giao dự kiến của một đơn bán hàng trong ERP. Không dùng cho phiếu đề xuất mua (mã PR-).")]
        async ([Description("Mã đơn hàng, dạng DH-xxxx (ví dụ: DH-1001)")] string orderCode, CancellationToken ct) =>
            await erp.GetOrderStatusAsync(orderCode, ct),
        name: "get_order_status");

    public string Permission => ErpPermissions.OrdersRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;

    public IReadOnlyList<string> GroundedArguments => ["orderCode"];
}
