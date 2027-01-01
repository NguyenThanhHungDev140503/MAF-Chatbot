using System.ComponentModel;
using ErpChatbot.Agent.Context;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class SearchItemsTool(IInventoryReader inventory) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tìm mặt hàng theo tên hoặc một phần tên để xem mã hàng và giá bán. Dùng khi người dùng hỏi giá hoặc hỏi có những loại hàng nào. Không dùng để hỏi còn bao nhiêu hàng.")]
        async (
            [Description("Tên hoặc một phần tên hàng, ví dụ: màn hình")] string keyword,
            [Description("Số trang, bắt đầu từ 1")] int page = 1,
            CancellationToken ct = default) =>
        {
            var found = await inventory.SearchItemsAsync(keyword, Math.Max(1, page), ct);
            return ToolResult.Page(found,
                items => items.Select(i => new { i.ItemCode, i.ItemName, i.Unit, Price = ErpFormat.Money(i.SalePrice) }),
                "Không có mặt hàng nào khớp.");
        },
        name: "search_items");

    public string Permission => ErpPermissions.InventoryRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;
}
