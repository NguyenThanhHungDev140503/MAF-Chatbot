using System.ComponentModel;
using System.Globalization;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class GetCustomerDebtTool(IErpDataService erp) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tra cứu thông tin công nợ hiện tại và hạn thanh toán của khách hàng trong ERP.")]
        async ([Description("Mã khách hàng, dạng KH-xxx (ví dụ: KH-001)")] string customerCode, CancellationToken ct) =>
        {
            var d = await erp.GetCustomerDebtAsync(customerCode, ct);
            // Model nhỏ đọc số thô 45000000 thành "45 tỷ": chỉ đưa chuỗi đã định dạng để model chép lại.
            var debt = $"{d.DebtAmount.ToString("#,##0.##", CultureInfo.GetCultureInfo("vi-VN"))} {d.Currency}";
            return new { d.CustomerCode, d.CustomerName, Debt = debt, d.DueDate };
        },
        name: "get_customer_debt");

    public string Permission => ErpPermissions.DebtRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;

    public IReadOnlyList<string> GroundedArguments => ["customerCode"];
}
