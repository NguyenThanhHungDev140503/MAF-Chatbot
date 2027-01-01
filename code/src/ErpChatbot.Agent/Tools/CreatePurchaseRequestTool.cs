using System.ComponentModel;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class CreatePurchaseRequestTool(IPurchaseRequestService purchases) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tạo phiếu đề xuất mua hàng (Purchase Request) mới trong ERP. Thao tác này là thao tác GHI dữ liệu.")]
        async (
            [Description("Mã sản phẩm cần mua, dạng SP-xxx")] string productCode,
            [Description("Số lượng cần mua (số nguyên dương > 0)")] int quantity,
            CancellationToken ct) =>
            await purchases.CreatePurchaseRequestAsync(productCode, quantity, ct),
        name: "create_purchase_request");

    public string Permission => ErpPermissions.PurchaseRequestCreate;

    public Func<ApprovalContext, ApprovalDecision>? Approval => PurchaseRequestApproval.Evaluate;

    public IReadOnlyList<string> GroundedArguments => ["productCode"];
}
