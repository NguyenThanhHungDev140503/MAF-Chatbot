using ErpChatbot.Agent.Pipeline;
using ErpChatbot.Agent.Services;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Tests.Agent.TestSupport;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using FluentAssertions;

namespace ErpChatbot.Tests.Agent;

public class AgentPipelineTests
{
    private sealed class RecordingStep(string name, int order, List<string> log) : IAgentStep
    {
        public int Order => order;

        public AIAgentBuilder Apply(AIAgentBuilder builder) => builder.Use(
            runFunc: async (msgs, session, opts, inner, ct) =>
            {
                log.Add($"in:{name}");
                var r = await inner.RunAsync(msgs, session, opts, ct);
                log.Add($"out:{name}");
                return r;
            },
            runStreamingFunc: null);
    }

    // Tool giả tên get_stock, đếm số lần thực thi.
    private sealed class FakeStockTool(Action onCall) : IErpTool
    {
        public AIFunction Function { get; } = AIFunctionFactory.Create(
            (string productCode) =>
            {
                onCall();
                return $"tồn {productCode}: 1";
            },
            name: "get_stock");

        public string Permission => ErpPermissions.InventoryRead;
        public Func<ApprovalContext, ApprovalDecision>? Approval => null;
    }

    [Fact]
    public async Task Build_AppliesStepsByOrder_LowerOrderIsOuter()
    {
        var log = new List<string>();
        var client = new ScriptedChatClient([new TextContent("ok")]);
        // Đăng ký ngược: B (200) trước, A (100) sau.
        var pipeline = TestToolGuards.Pipeline(
            client,
            TestToolCatalog.Default(new ErpChatbot.Infrastructure.Services.InMemoryErpDataService()),
            new UserContext("sales_user"),
            [new RecordingStep("B", 200, log), new RecordingStep("A", 100, log)],
            Options.Create(new ErpOptions()));

        await pipeline.Build().RunAsync("hi");

        log.Should().Equal("in:A", "in:B", "out:B", "out:A");
    }

    [Fact]
    public async Task Build_StopsToolLoopWithinFiveIterations()
    {
        int calls = 0;
        var turns = Enumerable.Range(0, 8)
            .Select(i => (AIContent[])[new FunctionCallContent($"c{i}", "get_stock", new Dictionary<string, object?> { ["productCode"] = "SP-001" })])
            .ToArray();
        var client = new ScriptedChatClient(turns);
        var pipeline = TestToolGuards.Pipeline(
            client,
            new ErpChatbot.Agent.Tools.ToolCatalog([new FakeStockTool(() => calls++)]),
            new UserContext("sales_user"),
            [],
            Options.Create(new ErpOptions()));

        var run = () => pipeline.Build().RunAsync("Tồn kho SP-001?");

        await run.Should().NotThrowAsync();
        calls.Should().Be(5); // MaximumIterationsPerRequest = 5: hạ hoặc nâng giới hạn sẽ làm test này đỏ
    }

    [Fact]
    public async Task Build_RbacBlocksToolBeforeItRuns_WhenUserLacksPermission()
    {
        // Chứng minh chính lớp RBAC (FunctionInvoker của pipeline) chặn: user không có quyền thì tool không bao giờ chạy.
        int calls = 0;
        var client = new ScriptedChatClient(
            [new FunctionCallContent("c1", "get_stock", new Dictionary<string, object?> { ["productCode"] = "SP-001" })],
            [new TextContent("không có quyền")]);
        var pipeline = TestToolGuards.Pipeline(
            client,
            new ErpChatbot.Agent.Tools.ToolCatalog([new FakeStockTool(() => calls++)]),
            new DenyAllUserContext(),
            [],
            Options.Create(new ErpOptions()));

        var response = await pipeline.Build().RunAsync("Tồn kho SP-001?");

        calls.Should().Be(0);
        response.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>()
            .Should().ContainSingle().Which.Result.Should().BeOfType<ErpChatbot.Agent.Security.ToolSecurityError>();
    }
}
