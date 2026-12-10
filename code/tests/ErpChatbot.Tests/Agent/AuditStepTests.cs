using ErpChatbot.Agent.Pipeline;
using ErpChatbot.Agent.Services;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Xunit;

namespace ErpChatbot.Tests.Agent;

public class AuditStepTests
{
    private static AgentPipeline BuildPipeline(ScriptedChatClient client, IAuditSink sink, bool includePrompt = false) =>
        TestToolGuards.Pipeline(
            client,
            TestToolCatalog.Default(new InMemoryErpDataService()),
            new UserContext("sales_user"),
            [new AuditStep(sink, new UserContext("sales_user"), Options.Create(new AuditOptions { IncludePrompt = includePrompt }))],
            Options.Create(new ErpOptions()));

    [Fact]
    public async Task RunAsync_RecordsOneEntry()
    {
        var sink = new InMemoryAuditSink();
        var pipeline = BuildPipeline(new ScriptedChatClient([new TextContent("ok")]), sink);

        var response = await pipeline.Build().RunAsync("xin chào");

        response.Text.Should().Contain("ok");
        var entry = sink.Entries.Single();
        entry.Operation.Should().Be("run");
        entry.User.Should().Be("sales_user");
        entry.Success.Should().BeTrue();
        entry.DurationMs.Should().BeGreaterThanOrEqualTo(0);
        entry.Prompt.Should().BeNull();
    }

    [Fact]
    public async Task RunStreamingAsync_RecordsOneEntry()
    {
        var sink = new InMemoryAuditSink();
        var pipeline = BuildPipeline(new ScriptedChatClient([new TextContent("ok")]), sink);

        await foreach (var _ in pipeline.Build().RunStreamingAsync("xin chào"))
        {
        }

        var entry = sink.Entries.Single();
        entry.Operation.Should().Be("stream");
        entry.Success.Should().BeTrue();
    }

    [Fact]
    public async Task Streaming_StillYieldsMultipleUpdates_AndRecordsAfterStreamEnds()
    {
        var sink = new InMemoryAuditSink();
        var client = new ScriptedChatClient([new TextContent("một"), new TextContent("hai")])
        {
            DelayBetweenUpdates = TimeSpan.FromMilliseconds(50),
        };
        var agent = BuildPipeline(client, sink).Build();

        var updates = new List<AgentResponseUpdate>();
        var countAfterFirst = -1;
        await foreach (var update in agent.RunStreamingAsync("xin chào"))
        {
            if (updates.Count == 0)
            {
                countAfterFirst = sink.Entries.Count;
            }
            updates.Add(update);
        }

        updates.Count.Should().BeGreaterThan(1);
        countAfterFirst.Should().Be(0);
        // Chỉ có một khoảng nghỉ 50ms giữa hai update (ScriptedChatClient không nghỉ trước update đầu).
        sink.Entries.Single().DurationMs.Should().BeGreaterThanOrEqualTo(40);
    }

    [Fact]
    public async Task IncludePromptFalse_PromptIsNull()
    {
        var sink = new InMemoryAuditSink();
        var pipeline = BuildPipeline(new ScriptedChatClient([new TextContent("ok")]), sink, includePrompt: false);

        await pipeline.Build().RunAsync("xin chào");

        sink.Entries.Single().Prompt.Should().BeNull();
    }

    [Fact]
    public async Task IncludePromptTrue_PromptIsStored()
    {
        var sink = new InMemoryAuditSink();
        var pipeline = BuildPipeline(new ScriptedChatClient([new TextContent("ok")]), sink, includePrompt: true);

        await pipeline.Build().RunAsync("xin chào");

        sink.Entries.Single().Prompt.Should().Be("xin chào");
    }

    [Fact]
    public async Task WhenSinkThrows_ChatStillReturnsResponse()
    {
        var pipeline = BuildPipeline(new ScriptedChatClient([new TextContent("ok")]), new ThrowingAuditSink());

        var response = await pipeline.Build().RunAsync("xin chào");

        response.Text.Should().Contain("ok");
    }

    [Fact]
    public async Task WhenCancelledMidStream_RecordsEntryWithSuccessFalse()
    {
        var sink = new InMemoryAuditSink();
        var client = new ScriptedChatClient([new TextContent("một"), new TextContent("hai")])
        {
            DelayBetweenUpdates = TimeSpan.FromMilliseconds(50),
        };
        var agent = BuildPipeline(client, sink).Build();
        using var cts = new CancellationTokenSource();

        var act = async () =>
        {
            await foreach (var _ in agent.RunStreamingAsync("xin chào", cancellationToken: cts.Token))
            {
                cts.Cancel();
            }
        };

        await act.Should().ThrowAsync<OperationCanceledException>();
        sink.Entries.Single().Success.Should().BeFalse();
    }

    private sealed class ThrowingAuditSink : IAuditSink
    {
        public void Record(AuditEntry entry) => throw new InvalidOperationException("đĩa đầy");
    }
}
