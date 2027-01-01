using System.ComponentModel;
using ErpChatbot.Agent.Context;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class ListOrdersTool(IOrderReader orders, ICustomerReader customers, BusinessClock clock) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Liệt kê đơn bán hàng, mới nhất trước. Lọc được theo khách hàng, trạng thái và khoảng thời gian.")]
        async (
            [Description("Tên công ty, tên người liên hệ hoặc mã khách (KH-001), đúng như người dùng nói. Bỏ trống = mọi khách.")] string? customer = null,
            [Description("Khoảng ngày đặt hàng: All, Today (hôm nay), ThisMonth (tháng này), LastMonth (tháng trước), ThisYear (năm nay)")] Period period = Period.All,
            [Description("Trạng thái đơn: Pending (chờ xuất), Shipping (đang giao), Delivered (đã giao), Cancelled (đã huỷ). Bỏ trống = mọi trạng thái.")] OrderStatus? status = null,
            [Description("Số trang, bắt đầu từ 1")] int page = 1,
            CancellationToken ct = default) =>
        {
            CustomerInfo? who = null;
            if (!string.IsNullOrWhiteSpace(customer))
            {
                var (match, stop) = await CustomerResolver.ResolveAsync(customers, customer, ct);
                if (match is null) return stop!;
                who = match;
            }

            var range = PeriodRange.Of(period, clock.Today);
            var found = await orders.ListOrdersAsync(new OrderQuery(who?.CustomerCode, status, range, Math.Max(1, page)), ct);
            object Data(IReadOnlyList<OrderInfo> rows) =>
                new { range.From, range.To, Customer = who?.CustomerName, Orders = rows.Select(ErpFormat.Order) };

            var result = ToolResult.Page(found, Data, "Không có đơn hàng nào khớp điều kiện.");
            return result.Data is null ? result with { Data = Data([]) } : result;
        },
        name: "list_orders");

    public string Permission => ErpPermissions.OrdersRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;

    public IReadOnlyList<string> NameOrCodeArguments => ["customer"];
}
