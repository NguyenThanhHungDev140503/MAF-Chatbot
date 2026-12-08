using ErpChatbot.Tests.Agent.TestSupport;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Infrastructure.Services;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using FluentAssertions;

namespace ErpChatbot.Tests.Agent;

public class ErpToolsTests
{
    [Fact]
    public void GetTools_ReturnsAll5Tools_ForEveryRole_PermissionsAreEnforcedAtRuntime()
    {
        IErpDataService erpService = new InMemoryErpDataService();
        var tools = TestToolCatalog.Default(erpService).Tools;

        tools.Should().HaveCount(5);

        tools.Should().Contain(t => t.Name == "get_stock");
        tools.Should().Contain(t => t.Name == "get_order_status");
        tools.Should().Contain(t => t.Name == "list_low_stock");
        tools.Should().Contain(t => t.Name == "get_customer_debt");
        tools.Should().Contain(t => t.Name == "create_purchase_request");

        var prTool = tools.First(t => t.Name == "create_purchase_request");
        prTool.Should().BeOfType<ApprovalRequiredAIFunction>();
    }

    [Theory]
    [InlineData("KH-001", "45.000.000 VND")]
    [InlineData("KH-002", "120.500.000 VND")]
    [InlineData("KH-003", "0 VND")]
    public async Task GetCustomerDebt_ReturnsOnlyFormattedAmountToModel(string customerCode, string expected)
    {
        var tool = (AIFunction)TestToolCatalog.Default(new InMemoryErpDataService()).Tools.First(t => t.Name == "get_customer_debt");

        var result = await tool.InvokeAsync(new AIFunctionArguments { ["customerCode"] = customerCode });

        // Model nhỏ đọc số thô 45000000 thành "45 tỷ": JSON gửi model không được chứa số thô.
        var json = (System.Text.Json.JsonElement)result!;
        json.GetProperty("debt").GetString().Should().Be(expected);
        json.TryGetProperty("debtAmount", out _).Should().BeFalse();
        json.GetProperty("customerCode").GetString().Should().Be(customerCode);
    }
}
