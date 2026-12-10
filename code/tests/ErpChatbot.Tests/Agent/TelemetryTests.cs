using System.Collections.Concurrent;
using System.Diagnostics;
using ErpChatbot.Agent.Pipeline;
using ErpChatbot.Agent.Services;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using FluentAssertions;
using Xunit.Abstractions;

namespace ErpChatbot.Tests.Agent;

public class TelemetryTests
{
    private readonly ITestOutputHelper _output;

    public TelemetryTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // Tool giả tên get_stock, đếm số lần thực thi.
    private sealed class CountingStockTool(Action onCall) : IErpTool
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

    private static AgentPipeline CreatePipeline(IChatClient client, ToolCatalog catalog) =>
        TestToolGuards.Pipeline(client, catalog, new UserContext("sales_user"), [new TelemetryStep()], Options.Create(new ErpOptions()));

    // ActivityListener là toàn cục nên lọc theo TraceId của root để tránh lẫn span từ test song song.
    private static async Task<List<System.Diagnostics.Activity>> CollectSpansAsync(Func<Task> scenario)
    {
        var bag = new ConcurrentBag<System.Diagnostics.Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => bag.Add(a),
        };
        ActivitySource.AddActivityListener(listener);

        using var testSource = new ActivitySource("ErpChatbot.Tests");
        ActivityTraceId traceId;
        using (var root = testSource.StartActivity("test-root")!)
        {
            traceId = root.TraceId;
            await scenario();
        }

        return bag.Where(a => a.TraceId == traceId).ToList();
    }

    [Fact]
    public async Task OneChatSpanPerModelCall()
    {
        var client = new ScriptedChatClient(
            [new FunctionCallContent("c1", "get_stock", new Dictionary<string, object?> { ["productCode"] = "SP-001" })],
            [new TextContent("xong")]);
        var pipeline = CreatePipeline(client, TestToolCatalog.Default(new InMemoryErpDataService()));

        var spans = await CollectSpansAsync(() => pipeline.Build().RunAsync("Tồn kho SP-001?"));

        client.ModelCalls.Should().Be(2);
        // Đếm theo DisplayName: OperationName của span invoke_agent cũng là "chat" nên đếm theo đó sẽ đếm nhầm.
        spans.Count(a => a.DisplayName.StartsWith("chat")).Should().Be(client.ModelCalls);
        spans.Count(a => a.DisplayName.StartsWith("invoke_agent")).Should().Be(1);
        spans.Count(a => a.DisplayName.StartsWith("execute_tool get_stock")).Should().Be(1);
    }

    [Fact]
    public async Task RbacRunsExactlyOncePerToolCall()
    {
        int calls = 0;
        var client = new ScriptedChatClient(
            [new FunctionCallContent("c1", "get_stock", new Dictionary<string, object?> { ["productCode"] = "SP-001" })],
            [new TextContent("xong")]);
        var pipeline = CreatePipeline(client, new ToolCatalog([new CountingStockTool(() => calls++)]));

        await CollectSpansAsync(() => pipeline.Build().RunAsync("Tồn kho SP-001?"));

        calls.Should().Be(1);
    }

    // Tool luôn ném lỗi chứa chi tiết nội bộ (giả lập SQL).
    private sealed class ThrowingStockTool : IErpTool
    {
        private static string Throw(string productCode) => throw new InvalidOperationException("SECRET-SQL: SELECT * FROM stock");

        public AIFunction Function { get; } = AIFunctionFactory.Create(Throw, name: "get_stock");
        public string Permission => ErpPermissions.InventoryRead;
        public Func<ApprovalContext, ApprovalDecision>? Approval => null;
    }

    [Fact]
    public async Task ToolFailure_DetailNotWrittenToSpans()
    {
        FunctionCallContent Call(string id) =>
            new(id, "get_stock", new Dictionary<string, object?> { ["productCode"] = "SP-001" });
        var client = new ScriptedChatClient([Call("c1")], [Call("c2")], [Call("c3")], [new TextContent("xong")]);
        var pipeline = CreatePipeline(client, new ToolCatalog([new ThrowingStockTool()]));

        var spans = await CollectSpansAsync(async () =>
        {
            try { await pipeline.Build().RunAsync("Tồn kho SP-001?"); }
            catch (Exception) { /* framework có thể ném lại sau 2 lỗi liên tiếp; điều cần kiểm là span */ }
        });

        spans.Should().NotBeEmpty();
        // StatusDescription là nơi lớp OTel ghi Message của exception; không được chứa chi tiết gốc.
        spans.Should().NotContain(a => (a.StatusDescription ?? "").Contains("SECRET-SQL"));
        spans.Should().NotContain(a => a.TagObjects.Any(t => t.Value != null && t.Value.ToString()!.Contains("SECRET-SQL")));
        spans.Should().NotContain(a => a.Events.Any(e => e.Tags.Any(t => t.Value != null && t.Value.ToString()!.Contains("SECRET-SQL"))));
    }

    [Fact]
    public async Task SensitiveContentNotCapturedByDefault()
    {
        var client = new ScriptedChatClient([new TextContent("đã nhận")]);
        var pipeline = CreatePipeline(client, TestToolCatalog.Default(new InMemoryErpDataService()));

        var spans = await CollectSpansAsync(() => pipeline.Build().RunAsync("Mã bí mật SECRET-123 là gì?"));

        spans.Should().NotBeEmpty();
        spans.Should().NotContain(a => a.TagObjects.Any(t => t.Value != null && t.Value.ToString()!.Contains("SECRET-123")));
    }

    [Fact]
    public async Task BlockedToolSpan_Characterization()
    {
        var client = new ScriptedChatClient(
            [new FunctionCallContent("c1", "get_customer_debt", new Dictionary<string, object?> { ["customerCode"] = "KH-001" })],
            [new TextContent("Không có quyền")]);
        var pipeline = CreatePipeline(client, TestToolCatalog.Default(new InMemoryErpDataService()));

        AgentResponse? response = null;
        var spans = await CollectSpansAsync(async () =>
        {
            response = await pipeline.Build().RunAsync("Công nợ KH-001?");
        });

        var results = response!.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().ToList();
        results.Should().ContainSingle().Which.Result.Should().BeOfType<ErpChatbot.Agent.Security.ToolSecurityError>();

        _output.WriteLine($"Span ({spans.Count}):");
        foreach (var s in spans)
        {
            _output.WriteLine($"  {s.DisplayName}");
        }

        // Quan sát thật (2026-12-04): RBAC chặn tool thì span execute_tool VẪN xuất hiện, nên trace thấy ai đã thử gọi.
        spans.Should().Contain(a => a.DisplayName.StartsWith("execute_tool get_customer_debt"));
    }
}
