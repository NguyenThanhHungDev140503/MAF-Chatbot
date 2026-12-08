using System.ComponentModel;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class GetStockTool(IErpDataService erp) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tra số lượng tồn kho hiện tại và vị trí kho của một mã sản phẩm trong ERP.")]
        async ([Description("Mã sản phẩm, dạng SP-xxx (ví dụ: SP-001)")] string productCode, CancellationToken ct) =>
            await erp.GetStockAsync(productCode, ct),
        name: "get_stock");

    public string Permission => ErpPermissions.InventoryRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;

    public IReadOnlyList<string> GroundedArguments => ["productCode"];
}
