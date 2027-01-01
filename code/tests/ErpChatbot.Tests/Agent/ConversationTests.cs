using ErpChatbot.Agent.Context;
using ErpChatbot.Agent.Services;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Agent;

// Hành vi Ngày 4, kiểm qua IErpAgentService (cùng cửa mà CLI dùng).
public sealed class ConversationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("conv-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private ErpAgentService Service(IChatClient model, IUserContext user, int maxHistoryTurns = 20) =>
        TestAgentFactory.Create(model, new InMemoryErpDataService(), user,
            Options.Create(new ErpOptions { MaxHistoryTurns = maxHistoryTurns }),
            new FileConversationStore(Options.Create(new ConversationOptions { Directory = _dir })));

    private static async Task Say(IErpAgentService service, string text)
    {
        await foreach (var _ in service.RunStreamingAsync(text, _ => Task.FromResult(true))) { }
    }

    private static async Task<bool> OpenLatest(IErpAgentService service) =>
        await service.OpenConversationAsync((await service.ListConversationsAsync())[0].Id);

    private static FunctionCallContent Call(string id, string tool, params (string Key, object Value)[] args) =>
        new(id, tool, args.ToDictionary(a => a.Key, a => (object?)a.Value));

    private static List<string> Texts(IEnumerable<ChatMessage> messages) => messages.Select(m => m.Text).ToList();

    [Fact]
    public async Task SavedConversation_ResumesAfterRestart()
    {
        var first = Service(new ScriptedChatClient([new TextContent("chào Hùng")]), new UserContext("sales_user"));
        await Say(first, "tôi là Hùng");

        var model = new ScriptedChatClient([new TextContent("bạn là Hùng")]);
        var restarted = Service(model, new UserContext("sales_user"));
        (await OpenLatest(restarted)).Should().BeTrue();
        await Say(restarted, "tôi là ai?");

        Texts(model.ReceivedMessages[0]).Should().ContainInOrder("tôi là Hùng", "chào Hùng", "tôi là ai?");
    }

    [Fact]
    public async Task OtherUser_CannotLoadMyConversation()
    {
        var user = new UserContext("accountant_user");
        var service = Service(new ScriptedChatClient([new TextContent("ok")]), user);
        await Say(service, "công nợ bí mật");
        var id = (await service.ListConversationsAsync())[0].Id;

        user.SwitchUser("sales_user");
        await service.ResetSessionAsync();

        (await service.ListConversationsAsync()).Should().BeEmpty();
        (await service.OpenConversationAsync(id)).Should().BeFalse();
        service.GetHistory().Should().BeEmpty();
    }

    [Fact]
    public async Task LoadingMissingConversation_KeepsCurrentOne()
    {
        var service = Service(new ScriptedChatClient([new TextContent("ok")]), new UserContext("sales_user"));
        await Say(service, "đang nói dở");

        (await service.OpenConversationAsync("khong-co")).Should().BeFalse();

        service.GetHistory().Should().Contain(new HistoryEntry("user", "đang nói dở"));
    }

    [Fact]
    public async Task History_ShowsTurnsAndToolNames_ButNotRawToolResults()
    {
        var model = new ScriptedChatClient(
            [Call("c1", "get_stock", ("item", "SP-001"))],
            [new TextContent("còn hàng")]);
        var service = Service(model, new UserContext("sales_user"));

        await Say(service, "SP-001 còn bao nhiêu?");

        service.GetHistory().Should().Equal(
            new HistoryEntry("user", "SP-001 còn bao nhiêu?"),
            new HistoryEntry("assistant", "[gọi get_stock]"),
            new HistoryEntry("assistant", "còn hàng"));
    }

    [Fact]
    public async Task ApprovedAndBlockedTools_SurviveSaveAndLoad()
    {
        var model = new ScriptedChatClient(
            [Call("c1", "create_purchase_request", ("productCode", "SP-003"), ("quantity", 5))],
            [new TextContent("đã tạo phiếu")],
            [Call("c2", "get_stock", ("item", "SP-999"))],   // mã bịa: GroundingGuard chặn
            [new TextContent("bạn cho mình mã đúng")]);
        var first = Service(model, new UserContext("sales_user"));
        await Say(first, "đặt mua 5 cái SP-003");
        await Say(first, "còn món kia?");

        var next = new ScriptedChatClient([new TextContent("tiếp tục")]);
        var restarted = Service(next, new UserContext("sales_user"));
        (await OpenLatest(restarted)).Should().BeTrue();
        await Say(restarted, "tiếp đi");

        Texts(next.ReceivedMessages[0]).Should().Contain("đặt mua 5 cái SP-003").And.Contain("còn món kia?");
    }

    [Fact]
    public async Task LongConversation_ModelGetsRecentTurnsOnly_HistoryKeepsEverything()
    {
        var model = new ScriptedChatClient(
            [Call("c1", "get_stock", ("item", "SP-001"))],
            [new TextContent("đáp 1")],
            [new TextContent("đáp 2")],
            [new TextContent("đáp 3")],
            [new TextContent("đáp 4")]);
        var service = Service(model, new UserContext("sales_user"), maxHistoryTurns: 2);

        foreach (var question in new[] { "SP-001?", "câu 2", "câu 3", "câu 4" })
        {
            await Say(service, question);
        }

        Texts(model.ReceivedMessages[^1]).Should().Contain("câu 4").And.NotContain("SP-001?");
        service.GetHistory().Select(h => h.Text).Should().ContainInOrder("SP-001?", "câu 2", "câu 3", "câu 4", "đáp 4");
    }

    // Hồi quy: cắt lịch sử không được làm lạc cặp "xin duyệt / trả lời duyệt" khi một lượt phải duyệt hai lần.
    [Fact]
    public async Task SmallHistoryWindow_StillHandlesTwoApprovalsInOneTurn()
    {
        var model = new ScriptedChatClient(
            [new TextContent("chào")],
            [Call("r1", "create_purchase_request", ("productCode", "SP-003"), ("quantity", 30))],
            [Call("r2", "create_purchase_request", ("productCode", "SP-003"), ("quantity", 25))],
            [new TextContent("đã tạo hai phiếu")],
            [new TextContent("còn gì nữa không")]);
        var service = Service(model, new UserContext("sales_user"), maxHistoryTurns: 1);

        await Say(service, "chào");
        await Say(service, "mua SP-003 hai lần");
        await Say(service, "cảm ơn");

        service.GetHistory().Select(h => h.Text).Should().ContainInOrder("chào", "mua SP-003 hai lần", "đã tạo hai phiếu", "cảm ơn");
        Texts(model.ReceivedMessages[^1]).Should().Contain("cảm ơn").And.NotContain("chào");
    }

    [Fact]
    public async Task EachConversation_IsSavedOnce_TitledByFirstQuestion()
    {
        var service = Service(new ScriptedChatClient([new TextContent("a")], [new TextContent("b")], [new TextContent("c")]), new UserContext("sales_user"));
        await service.ResetSessionAsync();
        (await service.ListConversationsAsync()).Should().BeEmpty();   // chưa chat thì chưa có file

        await Say(service, new string('x', 80));
        await Say(service, "câu hai");
        await service.ResetSessionAsync();
        await Say(service, "hội thoại hai");

        (await service.ListConversationsAsync()).Select(c => c.Title).Should().Equal("hội thoại hai", new string('x', 60));
    }

    [Fact]
    public async Task StoreFailure_KeepsAnswer_AndReportsNotSaved()
    {
        var service = TestAgentFactory.Create(new ScriptedChatClient([new TextContent("trả lời")]), new InMemoryErpDataService(),
            new UserContext("sales_user"), Options.Create(new ErpOptions()), new BrokenStore());

        var events = new List<AgentResponseEvent>();
        await foreach (var e in service.RunStreamingAsync("hỏi")) events.Add(e);

        events.OfType<AgentTextChunkEvent>().Should().ContainSingle(c => c.Text == "trả lời");
        events.OfType<ConversationNotSavedEvent>().Should().ContainSingle();
        events.Last().Should().BeOfType<AgentTurnCompletedEvent>();
    }

    [Fact]
    public async Task UserSwitchedWithoutReset_TurnIsRefused_AndNothingLeaks()
    {
        var user = new UserContext("accountant_user");
        var model = new ScriptedChatClient([new TextContent("công nợ 5 triệu")], [new TextContent("lộ")]);
        var service = Service(model, user);
        await Say(service, "công nợ KH-001?");

        user.SwitchUser("sales_user");

        await service.Invoking(s => Say(s, "nhắc lại")).Should().ThrowAsync<InvalidOperationException>();
        service.GetHistory().Should().BeEmpty();
        (await service.ListConversationsAsync()).Should().BeEmpty();
        model.ModelCalls.Should().Be(1);
    }

    private sealed class BrokenStore : IConversationStore
    {
        public Task SaveAsync(string owner, SavedConversation conversation, CancellationToken cancellationToken = default) => throw new IOException("đĩa đầy");
        public Task<SavedConversation?> LoadAsync(string owner, string id, CancellationToken cancellationToken = default) => Task.FromResult<SavedConversation?>(null);
        public Task<IReadOnlyList<ConversationSummary>> ListAsync(string owner, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ConversationSummary>>([]);
    }

    [Fact]
    public async Task UserContextProvider_TellsModelWhoIsAskingNow()
    {
        var user = new UserContext("sales_user");
        var model = new ScriptedChatClient([new TextContent("a")], [new TextContent("b")]);
        var catalog = new ToolCatalog([]);
        var agent = new AgentPipeline(model, catalog, TestToolGuards.Default(user, catalog), [], Options.Create(new ErpOptions()),
            [new ErpUserContextProvider(user, TestToolCatalog.Clock)]).Build();

        await agent.RunAsync("hi");
        user.SwitchUser("accountant_user");
        await agent.RunAsync("hi");

        model.ReceivedInstructions[0].Should().Contain("Nguyễn Văn Bán");
        model.ReceivedInstructions[1].Should().Contain("Trần Thị Kế Toán").And.NotContain("Nguyễn Văn Bán");
    }
}
