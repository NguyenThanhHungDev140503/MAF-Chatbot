using ErpChatbot.Cli;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Cli;

[Collection("Console")]
public sealed class ConversationCommandTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cli-conv-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<string> Run(params string[] lines)
    {
        var user = new UserContext("sales_user");
        var erp = Options.Create(new ErpOptions());
        var service = TestAgentFactory.Create(new ScriptedChatClient([new TextContent("chào bạn")]), new InMemoryErpDataService(), user, erp,
            new FileConversationStore(Options.Create(new ConversationOptions { Directory = _dir })));
        var handler = new CliCommandHandler(service, user, new LlmOptions(), erp.Value,
            [new LoadConversationCommand(service), new HistoryCommand(service)]);

        using var writer = new StringWriter();
        var original = Console.Out;
        Console.SetOut(writer);
        try
        {
            foreach (var line in lines)
            {
                if (await handler.HandleInputAsync(line, CancellationToken.None) == CliInputResult.SendToLlm)
                {
                    await foreach (var _ in service.RunStreamingAsync(line)) { }
                }
            }
        }
        finally
        {
            Console.SetOut(original);
        }

        return writer.ToString();
    }

    [Fact]
    public async Task Chat_New_LoadByNumber_BringsHistoryBack_WithoutSaving()
    {
        var output = await Run("xin chào", "/new", "/history", "/load", "/load 1", "/history");

        output.Should().Contain("Chưa có lịch sử").And.Contain("1. xin chào").And.ContainEquivalentOf("đã mở");
        output[output.IndexOf("đã mở", StringComparison.OrdinalIgnoreCase)..].Should().Contain("chào bạn");
    }

    [Fact]
    public async Task LoadWithNothingSavedOrBadNumber_GetsClearMessages()
    {
        (await Run("/load")).Should().Contain("Chưa có hội thoại nào");
        (await Run("xin chào", "/load 9", "/load abc", "/load 0")).Should().Contain("Không có hội thoại số");
    }

    [Fact]
    public async Task Help_ListsLoadAndHistory_ButNoSave()
    {
        var output = await Run("/help");

        output.Should().Contain("/load [số]").And.Contain("/history").And.NotContain("/save");
    }
}
