using System.Runtime.CompilerServices;
using ErpChatbot.Cli;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using FluentAssertions;
using Xunit;

namespace ErpChatbot.Tests.Cli;

[Collection("Console")]
public class CliCommandTests
{
    private class FakeAgentService : IErpAgentService
    {
        public Task<IReadOnlyList<ConversationSummary>> ListConversationsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> OpenConversationAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IReadOnlyList<HistoryEntry> GetHistory() => throw new NotSupportedException();

        public int ResetCalls { get; private set; }
        public int PromptCalls { get; private set; }
        public SessionStats Stats { get; } = new();

        public async IAsyncEnumerable<AgentResponseEvent> RunStreamingAsync(
            string userPrompt,
            Func<AgentApprovalRequiredEvent, Task<bool>>? approvalHandler = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            PromptCalls++;
            yield return new AgentTextChunkEvent("Phản hồi");
            await Task.Yield();
        }

        public Task ResetSessionAsync()
        {
            ResetCalls++;
            return Task.CompletedTask;
        }

        public SessionStats GetStats() => Stats;
    }

    [Fact]
    public async Task ProcessInput_WithResetCommand_ResetsSessionAndDoesNotCallLlm()
    {
        var service = new FakeAgentService();
        var handler = new CliCommandHandler(service, new LlmOptions(), new ErpOptions());

        var result = await handler.HandleInputAsync("/reset", CancellationToken.None);

        result.Should().Be(CliInputResult.Handled);
        service.ResetCalls.Should().Be(1);
        service.PromptCalls.Should().Be(0);
    }

    [Fact]
    public async Task ProcessInput_WithStatsCommand_ShowsStatsAndDoesNotCallLlm()
    {
        var service = new FakeAgentService();
        service.Stats.RecordTurn(50, 20);
        var handler = new CliCommandHandler(service, new LlmOptions(), new ErpOptions());

        using var sw = new StringWriter();
        var originalOut = Console.Out;
        Console.SetOut(sw);
        try
        {
            var result = await handler.HandleInputAsync("/stats", CancellationToken.None);
            result.Should().Be(CliInputResult.Handled);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        sw.ToString().Should().Contain("Số lượt trò chuyện: 1").And.Contain("50").And.Contain("20").And.Contain("70");
        service.PromptCalls.Should().Be(0);
    }

    [Fact]
    public async Task ProcessInput_WithExitCommand_ReturnsExitWithoutCallingLlm()
    {
        var service = new FakeAgentService();
        var handler = new CliCommandHandler(service, new LlmOptions(), new ErpOptions());

        var result = await handler.HandleInputAsync("/exit", CancellationToken.None);

        result.Should().Be(CliInputResult.Exit);
        service.PromptCalls.Should().Be(0);
        service.ResetCalls.Should().Be(0);
    }

    [Fact]
    public async Task ProcessInput_WithInfoCommand_DisplaysConfiguration()
    {
        var service = new FakeAgentService();
        var erpOptions = new ErpOptions { Instructions = "Chỉ dẫn thử nghiệm" };
        var handler = new CliCommandHandler(service, new LlmOptions(), erpOptions);

        using var sw = new StringWriter();
        var originalOut = Console.Out;
        Console.SetOut(sw);
        try
        {
            var result = await handler.HandleInputAsync("/info", CancellationToken.None);
            result.Should().Be(CliInputResult.Handled);
            sw.ToString().Should().Contain("Chỉ dẫn thử nghiệm");
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        service.PromptCalls.Should().Be(0);
    }

    [Fact]
    public async Task ProcessInput_WithInvalidSlashCommand_ShowsHintWithoutCallingLlm()
    {
        var service = new FakeAgentService();
        var handler = new CliCommandHandler(service, new LlmOptions(), new ErpOptions());

        var result = await handler.HandleInputAsync("/unknown", CancellationToken.None);

        result.Should().Be(CliInputResult.Handled);
        service.PromptCalls.Should().Be(0);
    }

    [Fact]
    public async Task ProcessInput_WithEmptyOrWhitespace_IsIgnoredWithoutCallingLlm()
    {
        var service = new FakeAgentService();
        var handler = new CliCommandHandler(service, new LlmOptions(), new ErpOptions());

        var result = await handler.HandleInputAsync("   ", CancellationToken.None);

        result.Should().Be(CliInputResult.Ignored);
        service.PromptCalls.Should().Be(0);
    }

    [Theory]
    [InlineData("/user", "[HƯỚNG DẪN]")]
    [InlineData("/user ghost_user", "[LỖI]")]
    public async Task TC31_UserCommand_InvalidOrMissingName_KeepsUserAndDoesNotReset(string input, string expectedOutput)
    {
        var service = new FakeAgentService();
        var userContext = new UserContext("sales_user");
        var handler = new CliCommandHandler(service, userContext, new LlmOptions(), new ErpOptions());

        using var sw = new StringWriter();
        var originalOut = Console.Out;
        Console.SetOut(sw);
        try
        {
            var result = await handler.HandleInputAsync(input, CancellationToken.None);
            result.Should().Be(CliInputResult.Handled);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        userContext.CurrentUser.Username.Should().Be("sales_user");
        service.ResetCalls.Should().Be(0);
        sw.ToString().Should().Contain(expectedOutput);
    }
}
