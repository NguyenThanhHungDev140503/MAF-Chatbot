using ErpChatbot.Agent.Pipeline;
using ErpChatbot.Agent.Security;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Agent.Services;

public sealed class AgentPipeline(
    IChatClient baseClient,
    ToolCatalog catalog,
    IUserContext user,
    IEnumerable<IAgentStep> steps,
    IOptions<ErpOptions> options,
    ILogger<AgentPipeline>? logger = null)
{
    public AIAgent Build()
    {
        var invoker = RbacFunctionInvoker.CreateInvoker(user, catalog, logger);

        var clientWithFunctions = new ChatClientBuilder(baseClient)
            .UseFunctionInvocation(configure: f =>
            {
                f.MaximumIterationsPerRequest = 5;          // Chặn vòng lặp vô hạn theo chuẩn Ex3
                f.MaximumConsecutiveErrorsPerRequest = 2;   // Ngắt nếu lỗi 2 lần liên tiếp
                f.IncludeDetailedErrors = false;            // Không lộ SQL/stack trace cho LLM
                f.AllowConcurrentInvocation = false;        // Thực thi tuần tự
                f.FunctionInvoker = invoker;
            })
            // OTel phải nằm TRONG lớp gọi hàm (Microsoft: FunctionInvocation ngoài, OpenTelemetry trong),
            // nếu không chỉ có 1 span chat cho cả vòng tool và không có span execute_tool.
            .UseOpenTelemetry(sourceName: ErpTelemetry.SourceName, configure: o => o.EnableSensitiveData = false)
            .Build();

        var builder = clientWithFunctions.AsAIAgent(
            instructions: options.Value.Instructions,
            name: options.Value.AssistantName,
            tools: catalog.Tools).AsBuilder();

        foreach (var step in steps.OrderBy(s => s.Order))
        {
            builder = step.Apply(builder);
        }

        return builder.Build();
    }
}
