using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public sealed class ToolCatalog
{
    private readonly Dictionary<string, IErpTool> _byName = new(StringComparer.OrdinalIgnoreCase);

    public ToolCatalog(IEnumerable<IErpTool> tools)
    {
        var list = new List<AITool>();
        foreach (var tool in tools)
        {
            var name = tool.Function.Name;
            if (!_byName.TryAdd(name, tool))
            {
                throw new ArgumentException($"Tên tool bị trùng (không phân biệt hoa thường): '{name.ToLowerInvariant()}'.", nameof(tools));
            }

            list.Add(tool.Approval is null ? tool.Function : new ApprovalRequiredAIFunction(tool.Function));
        }

        Tools = list;
    }

    public IList<AITool> Tools { get; }

    public string? PermissionOf(string toolName) =>
        _byName.TryGetValue(toolName, out var tool) ? tool.Permission : null;

    public IReadOnlyList<string> GroundedArgumentsOf(string toolName) =>
        _byName.TryGetValue(toolName, out var tool) ? tool.GroundedArguments : [];

    public Func<ApprovalContext, ApprovalDecision>? ApprovalOf(string toolName) =>
        _byName.TryGetValue(toolName, out var tool) ? tool.Approval : null;
}
