using System.ComponentModel;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class ListLowStockTool(IErpDataService erp) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Liệt kê danh sách các sản phẩm có số lượng tồn kho thấp hơn ngưỡng cho trước.")]
        async ([Description("Ngưỡng số lượng tồn kho, ví dụ 10")] int threshold, CancellationToken ct) =>
            await erp.ListLowStockAsync(threshold, ct),
        name: "list_low_stock");

    public string Permission => ErpPermissions.InventoryRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;
}
