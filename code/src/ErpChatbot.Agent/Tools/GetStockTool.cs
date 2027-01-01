using System.ComponentModel;
using ErpChatbot.Agent.Context;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class GetStockTool(IInventoryReader inventory) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tra số lượng tồn kho hiện tại của MỘT mặt hàng, theo từng kho. Nhận luôn tên hàng, không cần gọi search_items trước.")]
        async (
            [Description("Tên hàng hoặc mã hàng (SP-001), đúng như người dùng nói")] string item,
            [Description("Mã kho: HN hoặc HCM. Bỏ trống = tất cả kho.")] string? warehouse = null,
            CancellationToken ct = default) =>
        {
            var found = await inventory.SearchItemsAsync(item.Trim(), 1, ct);
            var (match, stop) = NameMatch.PickOne(found, item, i => new Candidate(i.ItemCode, i.ItemName));
            if (match is null) return stop!;

            var stock = await inventory.ListStockAsync(
                new StockQuery(match.ItemCode, string.IsNullOrWhiteSpace(warehouse) ? null : warehouse.Trim()), ct);
            return ToolResult.Page(stock, rows => rows, "Không có dữ liệu tồn của mặt hàng này ở kho được hỏi.");
        },
        name: "get_stock");

    public string Permission => ErpPermissions.InventoryRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;

    public IReadOnlyList<string> NameOrCodeArguments => ["item"];
}
