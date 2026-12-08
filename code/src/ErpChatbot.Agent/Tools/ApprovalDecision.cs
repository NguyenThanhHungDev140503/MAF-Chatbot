namespace ErpChatbot.Agent.Tools;

public sealed record ApprovalContext(string ToolName, IReadOnlyDictionary<string, object?> Arguments, int TurnQuantity, int Threshold);

public abstract record ApprovalDecision
{
    public sealed record Auto : ApprovalDecision;

    public sealed record Ask(string Message) : ApprovalDecision;

    public sealed record Deny(string Reason) : ApprovalDecision;
}
