using System.Text.Json;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Agent;

// Hỏi lại "phiếu tạo chưa?" phải có số liệu thật từ ERP, không để model đoán.
public class PurchaseRequestLookupTests
{
    private static FunctionCallContent Lookup(string code) =>
        new("q1", "get_purchase_request", new Dictionary<string, object?> { ["requestCode"] = code });

    private static async Task<string> Ask(InMemoryErpDataService erp, string username, string question, string code)
    {
        var model = new ScriptedChatClient([Lookup(code)], [new TextContent("ok")]);
        var service = TestAgentFactory.Create(model, erp, new UserContext(username), Options.Create(new ErpOptions()));
        await foreach (var _ in service.RunStreamingAsync(question)) { }

        return JsonSerializer.Serialize(model.ReceivedMessages[^1].SelectMany(m => m.Contents).OfType<FunctionResultContent>().Single().Result);
    }

    [Fact]
    public async Task ExistingRequest_ReturnsRealData()
    {
        var erp = new InMemoryErpDataService();
        var created = await erp.CreatePurchaseRequestAsync("SP-003", 5);

        var result = await Ask(erp, "sales_user", $"phiếu {created.RequestId} thế nào?", created.RequestId);

        result.Should().Contain(created.RequestId).And.Contain("SP-003");
    }

    [Fact]
    public async Task UnknownRequest_SaysNotFound()
    {
        var found = await new InMemoryErpDataService().GetPurchaseRequestAsync("pr-0000 ");

        found.Should().Be(new PurchaseRequestResult("PR-0000", "", 0, "Không tìm thấy"));
    }

    [Fact]
    public async Task MadeUpCode_IsBlocked()
    {
        var result = await Ask(new InMemoryErpDataService(), "sales_user", "phiếu vừa rồi thế nào?", "PR-1234");

        result.Should().Contain("ArgumentNotInRequest");
    }

    [Fact]
    public async Task UserWithoutPurchasePermission_IsDenied()
    {
        var result = await Ask(new InMemoryErpDataService(), "accountant_user", "phiếu PR-1234 thế nào?", "PR-1234");

        result.Should().Contain("PermissionDenied");
    }
}
