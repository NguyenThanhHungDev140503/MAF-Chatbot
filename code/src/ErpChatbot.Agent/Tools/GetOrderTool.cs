using System.ComponentModel;
using ErpChatbot.Agent.Context;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class GetOrderTool(IOrderReader orders) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Xem chi tiết MỘT đơn bán hàng: trạng thái, ngày giao, tổng tiền, các dòng hàng. Không dùng cho phiếu đề xuất mua (mã PR-).")]
        async ([Description("Mã đơn hàng, dạng DH-xxxx (ví dụ: DH-1001)")] string orderCode, CancellationToken ct) =>
        {
            var detail = await orders.FindOrderAsync(orderCode.Trim(), ct);
            return detail is null
                ? ToolResult.NotFound("Không thấy đơn này, hoặc người dùng không có quyền xem.")
                : ToolResult.Ok(new
                {
                    Order = ErpFormat.Order(detail.Order),
                    Lines = detail.Lines.Select(l => new { l.ItemCode, l.ItemName, l.Quantity, UnitPrice = ErpFormat.Money(l.UnitPrice) }),
                });
        },
        name: "get_order");

    public string Permission => ErpPermissions.OrdersRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;

    public IReadOnlyList<string> GroundedArguments => ["orderCode"];
}
