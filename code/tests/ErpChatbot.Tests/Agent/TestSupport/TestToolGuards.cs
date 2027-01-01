using ErpChatbot.Agent.Pipeline;
using ErpChatbot.Agent.Security;
using ErpChatbot.Agent.Services;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Agent.TestSupport;

// Bộ chốt mặc định giống composition root (Program.cs): quyền, kiểm mã, làm sạch lỗi.
public static class TestToolGuards
{
    public static IReadOnlyList<IToolGuard> Default(IUserContext user, ToolCatalog catalog, ILogger<ErrorSanitizerGuard>? logger = null) =>
    [
        new PermissionGuard(user, catalog),
        new GroundingGuard(catalog),
        new ErrorSanitizerGuard(logger),
        new ErpFailureGuard(),
    ];

    public static Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> CreateInvoker(
        IUserContext user, ToolCatalog catalog, ILogger<ErrorSanitizerGuard>? logger = null) =>
        ToolGuardChain.Create(Default(user, catalog, logger));

    public static AgentPipeline Pipeline(
        IChatClient client, ToolCatalog catalog, IUserContext user, IEnumerable<IAgentStep> steps, IOptions<ErpOptions> options) =>
        new(client, catalog, Default(user, catalog), steps, options);
}
