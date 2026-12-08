using Microsoft.Agents.AI;

namespace ErpChatbot.Agent.Pipeline;

// Order nhỏ hơn = nằm ngoài cùng (AgentPipeline áp theo thứ tự tăng dần).
public interface IAgentStep
{
    int Order { get; }
    AIAgentBuilder Apply(AIAgentBuilder builder);
}
