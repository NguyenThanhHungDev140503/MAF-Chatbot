using ErpChatbot.Core.Models;
using Microsoft.Agents.AI;

namespace ErpChatbot.Agent.Pipeline;

public sealed class TelemetryStep : IAgentStep
{
    public int Order => 200;

    public AIAgentBuilder Apply(AIAgentBuilder builder) =>
        builder.UseOpenTelemetry(sourceName: ErpTelemetry.SourceName, configure: o => o.EnableSensitiveData = false);
}
