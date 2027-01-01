using System.ComponentModel;
using ErpChatbot.Agent.Context;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class GetCustomerDebtTool(ICustomerReader customers) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Xem khách hàng hoặc công ty đang nợ bao nhiêu: tổng nợ, nợ quá hạn và hạn thanh toán.")]
        async (
            [Description("Tên công ty, tên người liên hệ hoặc mã khách (KH-001), đúng như người dùng nói")] string customer,
            CancellationToken ct) =>
        {
            var (match, stop) = await CustomerResolver.ResolveAsync(customers, customer, ct);
            if (match is null) return stop!;

            var debt = await customers.FindDebtAsync(match.CustomerCode, ct);
            return debt is null
                ? ToolResult.NotFound("Khách này chưa có dữ liệu công nợ.")
                : ToolResult.Ok(new
                {
                    debt.CustomerCode,
                    debt.CustomerName,
                    Debt = ErpFormat.Money(debt.DebtAmount, debt.Currency),
                    OverdueDebt = ErpFormat.Money(debt.OverdueAmount, debt.Currency),
                    debt.DueDate,
                });
        },
        name: "get_customer_debt");

    public string Permission => ErpPermissions.DebtRead;

    public Func<ApprovalContext, ApprovalDecision>? Approval => null;

    public IReadOnlyList<string> NameOrCodeArguments => ["customer"];
}
