using System.ComponentModel;
using ErpChatbot.Agent.Context;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class GetSalesSummaryTool(IOrderReader orders, BusinessClock clock) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tổng doanh số và số đơn trong một khoảng thời gian, không tính đơn đã huỷ.")]
        async (
            [Description("Khoảng ngày đặt hàng: All, Today (hôm nay), ThisMonth (tháng này), LastMonth (tháng trước), ThisYear (năm nay)")] Period period,
            CancellationToken ct) =>
        {
            var range = PeriodRange.Of(period, clock.Today);
            var sales = await orders.GetSalesSummaryAsync(range, ct);
            return ToolResult.Ok(new { range.From, range.To, sales.OrderCount, Total = ErpFormat.Money(sales.TotalAmount) });
        },
        name: "get_sales_summary");

    public string Permission => ErpPermissions.SalesRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;
}
