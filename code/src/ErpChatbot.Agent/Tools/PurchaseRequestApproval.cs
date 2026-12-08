namespace ErpChatbot.Agent.Tools;

public static class PurchaseRequestApproval
{
    public static ApprovalDecision Evaluate(ApprovalContext ctx)
    {
        if (!ctx.Arguments.TryGetValue("quantity", out var raw) || !int.TryParse(raw?.ToString(), out int qty) || qty <= 0)
        {
            return new ApprovalDecision.Deny("Số lượng đề xuất mua hàng phải là số nguyên dương (> 0).");
        }

        // long: tránh tràn int khi số lượng rất lớn làm tổng âm và lọt qua ngưỡng
        long cumulative = (long)ctx.TurnQuantity + qty;
        if (cumulative > ctx.Threshold)
        {
            return new ApprovalDecision.Ask($"Yêu cầu phê duyệt thực thi '{ctx.ToolName}' (Số lượng: {qty}, cộng dồn lượt: {cumulative})");
        }

        return new ApprovalDecision.Auto();
    }
}
