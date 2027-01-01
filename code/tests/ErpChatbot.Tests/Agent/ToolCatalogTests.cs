using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Tests.Agent;

public class ToolCatalogTests
{
    private sealed record FakeTool(string Name, string Permission, Func<ApprovalContext, ApprovalDecision>? Approval = null) : IErpTool
    {
        public AIFunction Function { get; } = AIFunctionFactory.Create(() => "ok", name: Name);
    }

    [Fact]
    public void Constructor_DuplicateNamesIgnoringCase_Throws()
    {
        var act = () => new ToolCatalog(new IErpTool[]
        {
            new FakeTool("get_stock", ErpPermissions.InventoryRead),
            new FakeTool("GET_STOCK", ErpPermissions.InventoryRead),
        });

        act.Should().Throw<ArgumentException>().WithMessage("*get_stock*");
    }

    [Fact]
    public void Tools_WrapsApprovalRequiredOnlyForToolsWithApproval()
    {
        var catalog = new ToolCatalog(new IErpTool[]
        {
            new FakeTool("read_tool", ErpPermissions.InventoryRead),
            new FakeTool("write_tool", ErpPermissions.PurchaseRequestCreate, _ => new ApprovalDecision.Auto()),
        });

        catalog.Tools.Single(t => t.Name == "read_tool").Should().NotBeOfType<ApprovalRequiredAIFunction>();
        catalog.Tools.Single(t => t.Name == "write_tool").Should().BeOfType<ApprovalRequiredAIFunction>();
    }

    [Fact]
    public void Find_UnknownName_ReturnsNull()
    {
        TestToolCatalog.Default(new InMemoryErpDataService()).Find("khong_ton_tai").Should().BeNull();
    }

    [Fact]
    public void Find_IsCaseInsensitive()
    {
        TestToolCatalog.Default(new InMemoryErpDataService()).Find("GET_STOCK")!.Permission.Should().Be(ErpPermissions.InventoryRead);
    }

    [Fact]
    public void RegisteredTools_EveryPermissionExistsInErpPermissions()
    {
        var known = typeof(ErpPermissions).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToHashSet();
        var tools = TestToolCatalog.AllTools(new InMemoryErpDataService());

        tools.Should().OnlyContain(t => known.Contains(t.Permission));
        tools.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.Function.Name));
    }

    [Fact]
    public void RegisteredTools_NamesMatchExpected()
    {
        var names = TestToolCatalog.AllTools(new InMemoryErpDataService()).Select(t => t.Function.Name);

        names.Should().BeEquivalentTo(new[] { "search_items", "get_stock", "list_low_stock", "list_orders", "get_order", "get_customer_debt", "get_sales_summary", "create_purchase_request", "get_purchase_request" });
    }

    [Fact]
    public void WriteTools_MustDeclareApproval()
    {
        // ToolCatalog chỉ bọc ApprovalRequiredAIFunction khi Approval != null, nên tool ghi quên khai báo sẽ chạy thẳng
        // (chỉ còn RBAC chặn). Cấm bằng test. Thêm quyền ghi mới vào danh sách này.
        var writePermissions = new[] { ErpPermissions.PurchaseRequestCreate };

        TestToolCatalog.AllTools(new InMemoryErpDataService())
            .Where(t => writePermissions.Contains(t.Permission))
            .Should().NotBeEmpty().And.OnlyContain(t => t.Approval != null);
    }
}
