using ErpChatbot.Agent.Services;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Agent;

public class StructuredOutputGuardTests
{
    private const string ValidJson = """{"items":[{"productCode":"SP-002","quantity":8},{"productCode":"SP-003","quantity":3}]}""";

    private static AIAgent BuildAgent(IChatClient client) =>
        TestToolGuards.Pipeline(
            client,
            TestToolCatalog.Default(new InMemoryErpDataService()),
            new UserContext("sales_user"),
            [],
            Options.Create(new ErpOptions())).Build();

    private static StructuredOutputGuard Guard(int retries) =>
        new(Options.Create(new LlmOptions { StructuredOutputRetries = retries }));

    [Fact]
    public async Task ValidJson_ReturnsSuccess_Attempts1()
    {
        var client = new ScriptedChatClient([new TextContent(ValidJson)]);

        var result = await Guard(0).RunAsync<LowStockReport>(BuildAgent(client), "hỏi", _ => null);

        result.IsSuccess.Should().BeTrue();
        result.Attempts.Should().Be(1);
        result.Value!.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task Retries0_BadJson_ReturnsError_ClientCalledOnce()
    {
        var client = new ScriptedChatClient([new TextContent("không phải json")]);

        var result = await Guard(0).RunAsync<LowStockReport>(BuildAgent(client), "hỏi", _ => null);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().NotBeNullOrEmpty();
        result.Attempts.Should().Be(1);
        client.ModelCalls.Should().Be(1);
    }

    [Fact]
    public async Task Retries1_BadThenGood_Succeeds_FeedbackNamesTheError()
    {
        var client = new ScriptedChatClient(
            [new TextContent("không phải json")],
            [new TextContent(ValidJson)]);

        var result = await Guard(1).RunAsync<LowStockReport>(BuildAgent(client), "hỏi", _ => null);

        result.IsSuccess.Should().BeTrue();
        result.Attempts.Should().Be(2);

        var feedback = client.ReceivedMessages[1].Last(m => m.Role == ChatRole.User).Text;
        feedback.Should().StartWith("Kết quả trước không hợp lệ:");
        feedback.Should().Contain("Không đọc được JSON đúng khuôn");
        feedback.Should().NotContain("SQL");
    }

    [Fact]
    public async Task Retries1_AlwaysBad_ReturnsErrorAfterTwoCalls_NoThrow()
    {
        var client = new ScriptedChatClient(
            [new TextContent("không phải json")],
            [new TextContent("vẫn không phải json")]);

        var act = () => Guard(1).RunAsync<LowStockReport>(BuildAgent(client), "hỏi", _ => null);

        var result = await act.Should().NotThrowAsync();
        result.Subject.IsSuccess.Should().BeFalse();
        result.Subject.Error.Should().NotBeNullOrEmpty();
        client.ModelCalls.Should().Be(2);
    }

    [Fact]
    public async Task ValidatorError_CountsAsFailure()
    {
        var client = new ScriptedChatClient([new TextContent(ValidJson)]);

        var result = await Guard(0).RunAsync<LowStockReport>(BuildAgent(client), "hỏi", _ => "mã lạ");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("mã lạ");
    }

    [Fact]
    public async Task EachRunUsesItsOwnSession()
    {
        var client = new ScriptedChatClient(
            [new TextContent(ValidJson)],
            [new TextContent(ValidJson)]);
        var agent = BuildAgent(client);
        var guard = Guard(0);

        await guard.RunAsync<LowStockReport>(agent, "prompt-một", _ => null);
        await guard.RunAsync<LowStockReport>(agent, "prompt-hai", _ => null);

        client.ModelCalls.Should().Be(2);
        client.ReceivedMessages[0].Any(m => m.Text.Contains("prompt-một")).Should().BeTrue();
        client.ReceivedMessages[1].Any(m => m.Text.Contains("prompt-một")).Should().BeFalse();
    }

    // Tool ném lỗi chứa chi tiết nội bộ (giả lập SQL): guard vẫn trả kết quả (không ném), và chi tiết đó không được lọt
    // vào tin gửi lại cho model cũng như vào StructuredResult.Error.
    private sealed class ThrowingStockTool : ErpChatbot.Agent.Tools.IErpTool
    {
        private static string Throw(string productCode) => throw new InvalidOperationException("SECRET-SQL: SELECT * FROM stock");

        public AIFunction Function { get; } = AIFunctionFactory.Create(Throw, name: "get_stock");
        public string Permission => ErpPermissions.InventoryRead;
        public Func<ErpChatbot.Agent.Tools.ApprovalContext, ErpChatbot.Agent.Tools.ApprovalDecision>? Approval => null;
    }

    [Fact]
    public async Task ToolFailure_NeverLeaksInternalDetailIntoFeedbackOrError()
    {
        FunctionCallContent Call(string id) =>
            new(id, "get_stock", new Dictionary<string, object?> { ["productCode"] = "SP-001" });
        var client = new ScriptedChatClient([Call("c1")], [Call("c2")], [Call("c3")], [Call("c4")], [new TextContent("không phải json")]);
        var agent = TestToolGuards.Pipeline(
            client,
            new ErpChatbot.Agent.Tools.ToolCatalog([new ThrowingStockTool()]),
            new UserContext("sales_user"),
            [],
            Options.Create(new ErpOptions())).Build();

        var result = await Guard(1).RunAsync<LowStockReport>(agent, "hỏi", _ => null); // không được ném

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().NotBeNullOrEmpty().And.NotContain("SECRET-SQL");
        var everythingModelSaw = client.ReceivedMessages
            .SelectMany(m => m)
            .SelectMany(m => m.Contents.Select(c => c is FunctionResultContent r ? r.Result?.ToString() : (c as TextContent)?.Text)) // chỉ Result được gửi cho model; Exception là thuộc tính cục bộ
            .Where(t => t is not null);
        everythingModelSaw.Should().NotContain(t => t!.Contains("SECRET-SQL"));
    }
}
