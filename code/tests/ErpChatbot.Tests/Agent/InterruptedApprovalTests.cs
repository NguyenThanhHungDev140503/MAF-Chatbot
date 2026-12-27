using System.Runtime.CompilerServices;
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

// Hồi quy: lượt chat bị ngắt SAU khi người dùng đã duyệt thì lượt sau model phải biết điều đã thật sự xảy ra,
// không được nghe "bị từ chối" (người dùng sẽ đặt lại thành hai phiếu).
public class InterruptedApprovalTests
{
    // Mất mạng ở đúng lần gọi model thứ failAt.
    private sealed class DroppingChatClient(ScriptedChatClient inner, int failAt) : IChatClient
    {
        private int _calls;

        public void Dispose() { }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (++_calls == failAt) throw new HttpRequestException("mất mạng");
            await foreach (var update in inner.GetStreamingResponseAsync(messages, options, cancellationToken)) yield return update;
        }
    }

    private static FunctionCallContent Buy(string callId, string product = "SP-003") =>
        new(callId, "create_purchase_request", new Dictionary<string, object?> { ["productCode"] = product, ["quantity"] = 5 });

    private sealed class CancelDuringCreateErp(CancellationTokenSource cts) : IErpDataService
    {
        public Task<PurchaseRequestResult> GetPurchaseRequestAsync(string requestCode, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<PurchaseRequestResult> CreatePurchaseRequestAsync(string productCode, int quantity, CancellationToken ct = default)
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        }

        public Task<StockInfo> GetStockAsync(string productCode, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<OrderStatusInfo> GetOrderStatusAsync(string orderCode, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<StockInfo>> ListLowStockAsync(int threshold, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CustomerDebtInfo> GetCustomerDebtAsync(string customerCode, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static IErpAgentService Service(IChatClient model, IErpDataService? erp = null) =>
        TestAgentFactory.Create(model, erp ?? new InMemoryErpDataService(), new UserContext("sales_user"), Options.Create(new ErpOptions()));

    private static async Task Say(IErpAgentService service, string text, Func<AgentApprovalRequiredEvent, bool>? approve = null, CancellationToken ct = default)
    {
        await foreach (var _ in service.RunStreamingAsync(text, e => Task.FromResult(approve?.Invoke(e) ?? true), ct)) { }
    }

    // Kết quả tool mà model nhận ở lần gọi cuối, theo CallId.
    private static Dictionary<string, string> ResultsSentToModel(ScriptedChatClient model) =>
        model.ReceivedMessages[^1].SelectMany(m => m.Contents).OfType<FunctionResultContent>()
            .ToDictionary(r => r.CallId, r => r.Result is string s ? s : JsonSerializer.Serialize(r.Result));

    [Fact]
    public async Task ConnectionLostAfterToolRan_NextTurnSeesRealResult()
    {
        var model = new ScriptedChatClient([Buy("c1")], [new TextContent("đã tạo")]);
        var service = Service(new DroppingChatClient(model, failAt: 2));

        await service.Invoking(s => Say(s, "mua 5 SP-003")).Should().ThrowAsync<HttpRequestException>();
        await Say(service, "xong chưa?");

        ResultsSentToModel(model)["c1"].Should().Contain("PR-").And.NotContain("rejected");
    }

    [Fact]
    public async Task ConnectionLostAfterToolRan_ResultIsAutoSaved()
    {
        var model = new ScriptedChatClient([Buy("c1")], [new TextContent("đã tạo")]);
        var service = Service(new DroppingChatClient(model, failAt: 2));

        await service.Invoking(s => Say(s, "mua 5 SP-003")).Should().ThrowAsync<HttpRequestException>();
        var id = (await service.ListConversationsAsync())[0].Id;
        await service.ResetSessionAsync();
        (await service.OpenConversationAsync(id)).Should().BeTrue();
        await Say(service, "xong chưa?");

        ResultsSentToModel(model)["c1"].Should().Contain("PR-");
    }

    [Fact]
    public async Task ApprovedAndRejectedInSameRound_EachKeepsItsOwnOutcome()
    {
        var model = new ScriptedChatClient([Buy("yes", "SP-003"), Buy("no", "SP-001")], [new TextContent("ok")]) { OneUpdatePerTurn = true };
        var service = Service(new DroppingChatClient(model, failAt: 2));

        await service.Invoking(s => Say(s, "mua SP-003 và SP-001", e => e.Arguments["productCode"]?.ToString() == "SP-003"))
            .Should().ThrowAsync<HttpRequestException>();
        await Say(service, "xong chưa?");

        var results = ResultsSentToModel(model);
        results["yes"].Should().Contain("PR-");
        results["no"].Should().Contain("từ chối").And.NotContain("PR-");
    }

    // Hủy khi tool ĐANG chạy: ERP có thể đã tạo phiếu hoặc chưa, không được đoán.
    [Fact]
    public async Task CancelledWhileToolRunning_NextTurnSaysOutcomeUnknown()
    {
        using var cts = new CancellationTokenSource();
        var model = new ScriptedChatClient([Buy("c1")], [new TextContent("để kiểm tra")]);
        var service = Service(model, new CancelDuringCreateErp(cts));

        await service.Invoking(s => Say(s, "mua 5 SP-003", ct: cts.Token)).Should().ThrowAsync<OperationCanceledException>();
        await Say(service, "xong chưa?");

        ResultsSentToModel(model)["c1"].Should().Contain("Không rõ kết quả").And.NotContain("rejected");
    }

    // Người gọi ngừng đọc stream giữa chừng (web: trình duyệt đóng) cũng phải ghi bù.
    [Fact]
    public async Task CallerStopsReadingAfterToolRan_NextTurnSeesRealResult()
    {
        var model = new ScriptedChatClient([Buy("c1")], [new TextContent("đã tạo")], [new TextContent("rồi")]);
        var service = Service(model);

        await foreach (var e in service.RunStreamingAsync("mua 5 SP-003", _ => Task.FromResult(true)))
        {
            if (e is AgentToolExecutionEvent) break;
        }
        await Say(service, "xong chưa?");

        ResultsSentToModel(model)["c1"].Should().Contain("PR-");
    }

    // Chưa ai trả lời duyệt thì phiếu chưa tạo: giữ hành vi "bị từ chối" của MAF.
    [Fact]
    public async Task InterruptedWhileWaitingForApproval_StaysNotExecuted()
    {
        var model = new ScriptedChatClient([Buy("c1")], [new TextContent("ok")]);
        var service = Service(model);

        await service.Invoking(s => Say(s, "mua 5 SP-003", _ => throw new OperationCanceledException()))
            .Should().ThrowAsync<OperationCanceledException>();
        await Say(service, "thôi");

        ResultsSentToModel(model)["c1"].Should().Contain("rejected").And.NotContain("PR-");
    }
}
