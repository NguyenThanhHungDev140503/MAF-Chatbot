using ErpChatbot.Agent.Context;
using ErpChatbot.Agent.Pipeline;
using ErpChatbot.Agent.Security;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Models;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Agent.Services;

public sealed class AgentPipeline(
    IChatClient baseClient,
    ToolCatalog catalog,
    IEnumerable<IToolGuard> guards,
    IEnumerable<IAgentStep> steps,
    IOptions<ErpOptions> options,
    IEnumerable<AIContextProvider>? contextProviders = null,   // thêm ngữ cảnh cho model: đăng ký trong DI
    ChatHistoryProvider? historyProvider = null)               // null = bộ nhớ + giới hạn Erp:MaxHistoryTurns
{
    public AIAgent Build()
    {
        var invoker = ToolGuardChain.Create(guards);

        var clientWithFunctions = new ChatClientBuilder(baseClient)
            .UseFunctionInvocation(configure: f =>
            {
                f.MaximumIterationsPerRequest = 5;          // Chặn vòng lặp vô hạn theo chuẩn Ex3
                f.MaximumConsecutiveErrorsPerRequest = 2;   // Ngắt nếu lỗi 2 lần liên tiếp
                f.IncludeDetailedErrors = false;            // Không lộ SQL/stack trace cho LLM
                f.AllowConcurrentInvocation = false;        // Thực thi tuần tự
                f.FunctionInvoker = invoker;                // chuỗi IToolGuard: quyền, kiểm mã, làm sạch lỗi
            })
            // OTel phải nằm TRONG lớp gọi hàm (Microsoft: FunctionInvocation ngoài, OpenTelemetry trong),
            // nếu không chỉ có 1 span chat cho cả vòng tool và không có span execute_tool.
            .UseOpenTelemetry(sourceName: ErpTelemetry.SourceName, configure: o => o.EnableSensitiveData = false)
            .Build();

        var builder = clientWithFunctions.AsAIAgent(new ChatClientAgentOptions
        {
            Id = "erp-assistant",   // cố định để log và session khớp nhau giữa các lần chạy
            Name = options.Value.AssistantName,
            ChatOptions = new ChatOptions { Instructions = options.Value.Instructions, Tools = catalog.Tools },
            AIContextProviders = contextProviders?.ToList(),
            ChatHistoryProvider = historyProvider ?? DefaultHistory(),
        }).AsBuilder();

        foreach (var step in steps.OrderBy(s => s.Order))
        {
            builder = step.Apply(builder);
        }

        return builder.Build();
    }

    // Mặc định: lưu trong bộ nhớ (đi theo session), lọc bớt lúc GỬI cho model; bản lưu giữ đủ.
    private InMemoryChatHistoryProvider DefaultHistory()
    {
        var maxTurns = options.Value.MaxHistoryTurns;
        return new InMemoryChatHistoryProvider(new InMemoryChatHistoryProviderOptions
        {
            ProvideOutputMessageFilter = maxTurns > 0 ? history => HistoryWindow.LastTurns(history, maxTurns) : null,
        });
    }
}
