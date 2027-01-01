using ErpChatbot.Agent.Services;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Agent;

public class ErpReportServiceTests
{
    private const string MatchingJson = """{"items":[{"productCode":"SP-002","warehouse":"HN","quantity":8},{"productCode":"SP-003","warehouse":"HN","quantity":3}]}""";

    private static ErpReportService CreateService(ScriptedChatClient client, IUserContext user)
    {
        var erp = new InMemoryErpDataService();
        var pipeline = TestToolGuards.Pipeline(client, TestToolCatalog.Default(erp), user, [], Options.Create(new ErpOptions()));
        var guard = new StructuredOutputGuard(Options.Create(new LlmOptions { StructuredOutputRetries = 0 }));
        return new ErpReportService(pipeline, guard, erp, user);
    }

    // Code đã gọi ERP và đưa số liệu vào câu hỏi, nên model chỉ cần trả đúng một lượt JSON.
    private static ScriptedChatClient ToolThenJson(int threshold, string json) => new([new TextContent(json)]);

    [Fact]
    public async Task Prompt_ContainsErpData_ModelCalledOnce()
    {
        var client = ToolThenJson(10, MatchingJson);

        await CreateService(client, new UserContext("sales_user")).GetLowStockReportAsync(10);

        client.ModelCalls.Should().Be(1);
        var prompt = string.Join("\n", client.ReceivedMessages[0].Select(m => m.Text));
        prompt.Should().Contain("SP-002: 8").And.Contain("SP-003: 3").And.NotContain("SP-001");
    }

    [Fact]
    public async Task NoInventoryPermission_ReturnsError_ModelNeverCalled()
    {
        var client = ToolThenJson(10, MatchingJson);

        var result = await CreateService(client, new DenyAllUserContext()).GetLowStockReportAsync(10);

        result.IsSuccess.Should().BeFalse();
        client.ModelCalls.Should().Be(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task ThresholdNotPositive_ReturnsError_ModelNeverCalled(int threshold)
    {
        var client = ToolThenJson(threshold, MatchingJson);

        var result = await CreateService(client, new UserContext("sales_user")).GetLowStockReportAsync(threshold);

        result.IsSuccess.Should().BeFalse();
        client.ModelCalls.Should().Be(0);
    }

    [Fact]
    public async Task MatchingModelOutput_Succeeds()
    {
        var client = ToolThenJson(10, MatchingJson);

        var result = await CreateService(client, new UserContext("sales_user")).GetLowStockReportAsync(10);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Items.Select(i => (i.ProductCode, i.Quantity))
            .Should().BeEquivalentTo([("SP-002", 8), ("SP-003", 3)]);
    }

    [Fact]
    public async Task ModelIncludesWrongItem_FailsValidation()
    {
        const string json = """{"items":[{"productCode":"SP-002","warehouse":"HN","quantity":8},{"productCode":"SP-003","warehouse":"HN","quantity":3},{"productCode":"SP-001","warehouse":"HN","quantity":124}]}""";
        var client = ToolThenJson(10, json);

        var result = await CreateService(client, new UserContext("sales_user")).GetLowStockReportAsync(10);

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task ModelInventsUnknownCode_FailsValidation()
    {
        const string json = """{"items":[{"productCode":"SP-999","warehouse":"HN","quantity":5}]}""";
        var client = ToolThenJson(10, json);

        var result = await CreateService(client, new UserContext("sales_user")).GetLowStockReportAsync(10);

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task ModelReportsWrongQuantity_FailsValidation()
    {
        // SP-002 thật là 8; model ghi 5 vẫn nằm trong khoảng [0, 10) nhưng sai so với ERP.
        const string json = """{"items":[{"productCode":"SP-002","warehouse":"HN","quantity":5},{"productCode":"SP-003","warehouse":"HN","quantity":3}]}""";
        var client = ToolThenJson(10, json);

        var result = await CreateService(client, new UserContext("sales_user")).GetLowStockReportAsync(10);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("SP-002").And.Contain("8");
    }

    [Fact]
    public async Task ModelRepeatsAnItem_FailsValidation()
    {
        const string json = """{"items":[{"productCode":"SP-002","warehouse":"HN","quantity":8},{"productCode":"SP-002","warehouse":"HN","quantity":8},{"productCode":"SP-003","warehouse":"HN","quantity":3}]}""";
        var client = ToolThenJson(10, json);

        var result = await CreateService(client, new UserContext("sales_user")).GetLowStockReportAsync(10);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("lặp");
    }

    [Fact]
    public async Task NoItemBelowThreshold_EmptyItemsIsValid()
    {
        var client = ToolThenJson(1, """{"items":[]}""");

        var result = await CreateService(client, new UserContext("sales_user")).GetLowStockReportAsync(1);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Items.Should().BeEmpty();
    }
}
