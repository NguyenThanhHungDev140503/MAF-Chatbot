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

    [Fact]
    public async Task Save_ThenLoad_ReturnsLatestContent()
    {
        await _store.SaveAsync("sales_user", "ca-sang", "một");
        await _store.SaveAsync("sales_user", "ca-sang", "hai");

        (await _store.LoadAsync("sales_user", "ca-sang")).Should().Be("hai");
    }

    [Fact]
    public async Task Load_MissingOrSomeoneElses_ReturnsNull()
    {
        await _store.SaveAsync("accountant_user", "so-no", "bí mật");

        (await _store.LoadAsync("sales_user", "so-no")).Should().BeNull();
        (await _store.LoadAsync("accountant_user", "khong-co")).Should().BeNull();
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("/etc/passwd")]
    [InlineData("..")]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("ten\n")]
    public async Task UnsafeNameOrOwner_IsRejected(string unsafeText)
    {
        await ((Func<Task>)(() => _store.SaveAsync("sales_user", unsafeText, "x"))).Should().ThrowAsync<ArgumentException>();
        await ((Func<Task>)(() => _store.LoadAsync("sales_user", unsafeText))).Should().ThrowAsync<ArgumentException>();
        await ((Func<Task>)(() => _store.SaveAsync(unsafeText, "ten", "x"))).Should().ThrowAsync<ArgumentException>();

        Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Should().BeEmpty();
    }
}
