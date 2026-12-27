using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Infrastructure;

public sealed class FileConversationStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("store-").FullName;
    private readonly FileConversationStore _store;

    public FileConversationStoreTests() =>
        _store = new FileConversationStore(Options.Create(new ConversationOptions { Directory = Path.Combine(_root, "conversations") }));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static SavedConversation Conversation(string id, string state = "x", int minute = 0) =>
        new(id, "tiêu đề " + id, new DateTimeOffset(2026, 1, 1, 8, minute, 0, TimeSpan.Zero), state);

    [Fact]
    public async Task Save_ThenLoad_ReturnsLatestContent()
    {
        await _store.SaveAsync("sales_user", Conversation("a", "một"));
        await _store.SaveAsync("sales_user", Conversation("a", "hai"));

        (await _store.LoadAsync("sales_user", "a")).Should().Be(Conversation("a", "hai"));
    }

    [Fact]
    public async Task List_ReturnsNewestFirst_OnlyMine_SkippingBrokenFiles()
    {
        await _store.SaveAsync("sales_user", Conversation("cu", minute: 1));
        await _store.SaveAsync("sales_user", Conversation("moi", minute: 2));
        await _store.SaveAsync("accountant_user", Conversation("so-no", minute: 3));
        var mine = Path.Combine(_root, "conversations", "sales_user");
        await File.WriteAllTextAsync(Path.Combine(mine, "hong.json"), "{ không phải json");
        await File.WriteAllTextAsync(Path.Combine(mine, "sai-khuon.json"), "{}");

        (await _store.ListAsync("sales_user")).Select(c => c.Id).Should().Equal("moi", "cu");
        (await _store.ListAsync("admin_user")).Should().BeEmpty();
    }

    [Fact]
    public async Task Load_MissingOrSomeoneElses_ReturnsNull()
    {
        await _store.SaveAsync("accountant_user", Conversation("so-no"));

        (await _store.LoadAsync("sales_user", "so-no")).Should().BeNull();
        (await _store.LoadAsync("accountant_user", "khong-co")).Should().BeNull();
    }

    [Fact]
    public async Task SavedFolder_IsReadableByOwnerOnly()
    {
        if (OperatingSystem.IsWindows()) return;

        await _store.SaveAsync("sales_user", Conversation("a"));

        var owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        File.GetUnixFileMode(Path.Combine(_root, "conversations", "sales_user")).Should().Be(owner);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("/etc/passwd")]
    [InlineData("..")]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("ten\n")]
    public async Task UnsafeIdOrOwner_IsRejected(string unsafeText)
    {
        await ((Func<Task>)(() => _store.SaveAsync("sales_user", Conversation(unsafeText)))).Should().ThrowAsync<ArgumentException>();
        await ((Func<Task>)(() => _store.LoadAsync("sales_user", unsafeText))).Should().ThrowAsync<ArgumentException>();
        await ((Func<Task>)(() => _store.SaveAsync(unsafeText, Conversation("ten")))).Should().ThrowAsync<ArgumentException>();
        await ((Func<Task>)(() => _store.ListAsync(unsafeText))).Should().ThrowAsync<ArgumentException>();

        Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Should().BeEmpty();
    }
}
