using ErpChatbot.Agent.Services;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Agent;

// OCP: thêm nguồn ngữ cảnh / nơi lưu lịch sử mới mà không sửa AgentPipeline.
public class AgentPipelineExtensionTests
{
    private sealed class FakeContext : AIContextProvider
    {
        protected override ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
            => new(new AIContext { Messages = [new ChatMessage(ChatRole.System, "NGU-CANH-THEM")] });
    }

    private sealed class FakeHistory : ChatHistoryProvider
    {
        protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(InvokingContext context, CancellationToken cancellationToken = default)
            => new([new ChatMessage(ChatRole.User, "LICH-SU-CU")]);
    }

    [Fact]
    public async Task Build_UsesInjectedContextAndHistoryProviders()
    {
        var client = new ScriptedChatClient([new TextContent("ok")]);
        var catalog = new ToolCatalog([]);
        var pipeline = new AgentPipeline(
            client, catalog, TestToolGuards.Default(new UserContext("sales_user"), catalog), [], Options.Create(new ErpOptions()),
            [new FakeContext()], new FakeHistory());

        await pipeline.Build().RunAsync("hi");

        client.ReceivedMessages[0].Select(m => m.Text).Should().Contain("NGU-CANH-THEM").And.Contain("LICH-SU-CU");
    }
}
