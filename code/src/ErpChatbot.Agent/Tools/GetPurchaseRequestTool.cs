using System.ComponentModel;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class GetPurchaseRequestTool(IPurchaseRequestService purchases) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tra cứu phiếu đề xuất mua hàng (Purchase Request, mã PR-xxxx) đã tạo: phiếu có tồn tại không và đang ở trạng thái nào.")]
        async ([Description("Mã phiếu đề xuất mua, dạng PR-xxxx")] string requestCode, CancellationToken ct) =>
            await purchases.GetPurchaseRequestAsync(requestCode, ct),
        name: "get_purchase_request");

    public string Permission => ErpPermissions.PurchaseRequestRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;

    public IReadOnlyList<string> GroundedArguments => ["requestCode"];
}
