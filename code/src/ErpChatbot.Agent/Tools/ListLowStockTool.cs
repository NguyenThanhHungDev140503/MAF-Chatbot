using System.ComponentModel;
using ErpChatbot.Agent.Context;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class ListLowStockTool(IInventoryReader inventory) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Liệt kê các mặt hàng sắp hết, tức tồn kho nhỏ hơn hoặc bằng một ngưỡng.")]
        async (
            [Description("Ngưỡng số lượng tồn kho, ví dụ 10")] int maxQuantity,
            [Description("Mã kho: HN hoặc HCM. Bỏ trống = tất cả kho.")] string? warehouse = null,
            [Description("Số trang, bắt đầu từ 1")] int page = 1,
            CancellationToken ct = default) =>
        {
            var stock = await inventory.ListStockAsync(new StockQuery(
                Warehouse: string.IsNullOrWhiteSpace(warehouse) ? null : warehouse.Trim(),
                MaxQuantity: maxQuantity,
                Page: Math.Max(1, page)), ct);
            return ToolResult.Page(stock, rows => rows, "Không có mặt hàng nào dưới ngưỡng này.");
        },
        name: "list_low_stock");

    public string Permission => ErpPermissions.InventoryRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;
}
