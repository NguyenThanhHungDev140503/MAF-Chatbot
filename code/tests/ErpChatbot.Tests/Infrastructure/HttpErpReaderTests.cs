using System.Net;
using System.Text;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Http;
using ErpChatbot.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Infrastructure;

public class HttpErpReaderTests
{
    private sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Reply(HttpStatusCode code, string body = "") =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static ErpApiClient Client(FakeHttp handler, UserContext? user = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://erp/") }, user ?? new UserContext("sales_user"),
            Options.Create(new ErpApiOptions { Tokens = { ["sales_user"] = "t-sales", ["admin_user"] = "t-admin" } }));

    private const string Order =
        """{"orderCode":"DH-1005","customerCode":"KH-004","customerName":"Sao Mai","orderDate":"2026-12-10","deliveryDate":null,"status":"Shipping","totalAmount":100,"costAmount":60,"internalNote":"bí mật","lines":[{"itemCode":"SP-001","itemName":"Phím","qty":2,"unitPrice":50}]}""";

    [Fact]
    public async Task FindOrder_MapsOnlyDeclaredColumns()
    {
        var order = await new HttpOrderReader(Client(new FakeHttp(_ => Reply(HttpStatusCode.OK, Order)))).FindOrderAsync("DH-1005");

        order!.Order.Status.Should().Be(OrderStatus.Shipping);
        order.Lines.Should().ContainSingle().Which.Quantity.Should().Be(2);
        order.ToString().Should().NotContain("bí mật");
    }

    [Fact]
    public async Task Token_FollowsTheCurrentUser_OnEveryRequest()
    {
        var handler = new FakeHttp(_ => Reply(HttpStatusCode.OK, Order));
        var user = new UserContext("sales_user");
        var reader = new HttpOrderReader(Client(handler, user));

        await reader.FindOrderAsync("DH-1005");
        user.SwitchUser("admin_user");
        await reader.FindOrderAsync("DH-1005");

        handler.Requests.Select(r => r.Headers.Authorization!.Parameter).Should().Equal("t-sales", "t-admin");
    }

    [Fact]
    public async Task UserWithoutToken_NeverCallsErp()
    {
        var handler = new FakeHttp(_ => Reply(HttpStatusCode.OK, Order));
        var reader = new HttpOrderReader(Client(handler, new UserContext("accountant_user")));

        var act = () => reader.FindOrderAsync("DH-1005");

        (await act.Should().ThrowAsync<ErpException>()).Which.Failure.Should().Be(ErpFailure.SessionExpired);
        handler.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "", ErpFailure.SessionExpired)]
    [InlineData(HttpStatusCode.Forbidden, "", ErpFailure.Forbidden)]
    [InlineData(HttpStatusCode.BadRequest, "", ErpFailure.Unavailable)]
    [InlineData(HttpStatusCode.InternalServerError, "", ErpFailure.Unavailable)]
    [InlineData(HttpStatusCode.OK, "<html>đăng nhập</html>", ErpFailure.Unavailable)]
    [InlineData(HttpStatusCode.OK, "{}", ErpFailure.Unavailable)]
    [InlineData(HttpStatusCode.OK, "null", ErpFailure.Unavailable)]
    [InlineData(HttpStatusCode.NotFound, "", ErpFailure.Unavailable)]   // 404 ở danh sách = sai cấu hình, không phải "không có"
    public async Task ListFailures_BecomeErpException(HttpStatusCode code, string body, ErpFailure expected)
    {
        var reader = new HttpInventoryReader(Client(new FakeHttp(_ => Reply(code, body))));

        var act = () => reader.SearchItemsAsync("x");

        (await act.Should().ThrowAsync<ErpException>()).Which.Failure.Should().Be(expected);
    }

    [Fact]
    public async Task SummaryNotFound_IsNotAnEmptySummary()
    {
        var reader = new HttpOrderReader(Client(new FakeHttp(_ => Reply(HttpStatusCode.NotFound))));

        await reader.Invoking(r => r.GetSalesSummaryAsync(default)).Should().ThrowAsync<ErpException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../sales")]
    public async Task OddCode_NeverReachesAnotherEndpoint(string code)
    {
        var handler = new FakeHttp(_ => Reply(HttpStatusCode.OK, Order));

        var order = await new HttpOrderReader(Client(handler)).FindOrderAsync(code);

        order.Should().BeNull();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Timeout_IsUnavailable_ButUserCancelStaysCancel()
    {
        var slow = new HttpOrderReader(Client(new FakeHttp(_ => throw new TaskCanceledException("timeout", new TimeoutException()))));
        (await slow.Invoking(r => r.FindOrderAsync("DH-1")).Should().ThrowAsync<ErpException>())
            .Which.Failure.Should().Be(ErpFailure.Unavailable);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await slow.Invoking(r => r.FindOrderAsync("DH-1", cts.Token)).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task StockQuery_SendsFiltersAndTheRowCap()
    {
        var handler = new FakeHttp(_ => Reply(HttpStatusCode.OK, """{"page":2,"pageSize":10,"total":0,"items":[]}"""));

        await new HttpInventoryReader(Client(handler)).ListStockAsync(new StockQuery(Warehouse: "HCM", MaxQuantity: 10, Page: 2));

        handler.Requests[0].RequestUri!.PathAndQuery.Should().Be("/api/stock?warehouse=HCM&maxQty=10&page=2&pageSize=10");
    }

    // Hợp đồng chung: cả bản RAM lẫn bản HTTP đều coi "không có" là null, không ném lỗi.
    [Fact]
    public async Task Contract_MissingThings_AreNullNotErrors()
    {
        var missing = new FakeHttp(_ => Reply(HttpStatusCode.NotFound));
        var ram = new InMemoryErpDataService();

        (await new HttpOrderReader(Client(missing)).FindOrderAsync("DH-9999")).Should().BeNull();
        (await ram.FindOrderAsync("DH-9999")).Should().BeNull();
        (await new HttpCustomerReader(Client(missing)).FindDebtAsync("KH-999")).Should().BeNull();
        (await ram.FindDebtAsync("KH-999")).Should().BeNull();
    }
}
