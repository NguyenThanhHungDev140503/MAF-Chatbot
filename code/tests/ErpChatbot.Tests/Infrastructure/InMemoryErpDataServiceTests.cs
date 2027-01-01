using ErpChatbot.Core.Models;
using ErpChatbot.Infrastructure.Services;
using FluentAssertions;

namespace ErpChatbot.Tests.Infrastructure;

public class InMemoryErpDataServiceTests
{
    private readonly InMemoryErpDataService _service = new();

    [Fact]
    public async Task ListStock_ByCode_ReturnsStock()
    {
        var stock = (await _service.ListStockAsync(new StockQuery("sp-001"))).Items.Should().ContainSingle().Subject;

        stock.ProductName.Should().Be("Bàn phím cơ K87");
        stock.Quantity.Should().Be(124);
        stock.Unit.Should().Be("cái");
    }

    [Fact]
    public async Task ListStock_UnknownProductOrWarehouse_IsEmptyNotError()
    {
        (await _service.ListStockAsync(new StockQuery("SP-999"))).Total.Should().Be(0);
        (await _service.ListStockAsync(new StockQuery("SP-001", "HCM"))).Total.Should().Be(0);
    }

    [Fact]
    public async Task ListStock_MaxQuantity_IsInclusive()
    {
        var items = (await _service.ListStockAsync(new StockQuery(MaxQuantity: 8))).Items;

        items.Select(i => i.ProductCode).Should().Equal("SP-003", "SP-002");
    }

    [Fact]
    public async Task SearchItems_IgnoresDiacritics()
    {
        (await _service.SearchItemsAsync("man hinh")).Items.Should().ContainSingle().Which.ItemCode.Should().Be("SP-003");
    }

    [Fact]
    public async Task FindOrder_ReturnsDetail_OrNull()
    {
        var order = await _service.FindOrderAsync("dh-1001");

        order!.Order.Customer.Should().Be("Công ty An Phát");
        order.Order.Status.Should().Be(OrderStatus.Shipping);
        (await _service.FindOrderAsync("DH-9999")).Should().BeNull();
    }

    [Fact]
    public async Task FindDebt_ReturnsDebt_OrNull()
    {
        (await _service.FindDebtAsync("KH-001"))!.DebtAmount.Should().Be(45000000m);
        (await _service.FindDebtAsync("KH-999")).Should().BeNull();
    }

    [Fact]
    public async Task CreatePurchaseRequestAsync_ValidInput_CreatesRequestWithPrPrefix()
    {
        var pr = await _service.CreatePurchaseRequestAsync("SP-003", 25);
        pr.RequestId.Should().StartWith("PR-");
        pr.ProductCode.Should().Be("SP-003");
        pr.Quantity.Should().Be(25);
        pr.Status.Should().Contain("Chờ phê duyệt");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(-100)]
    public async Task CreatePurchaseRequestAsync_NegativeOrZeroQuantity_ThrowsArgumentOutOfRangeException(int invalidQty)
    {
        var act = async () => await _service.CreatePurchaseRequestAsync("SP-003", invalidQty);
        await act.Should().ThrowAsync<ArgumentOutOfRangeException>()
            .WithMessage("*Số lượng đề xuất mua hàng phải là số nguyên dương*");
    }
}
