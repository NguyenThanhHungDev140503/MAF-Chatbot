using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

// ChatHistoryProvider tự viết: lịch sử nằm ở file <folder>/<conversationId>.json, session chỉ giữ conversationId.
// Ba luật an toàn (thay File.* bằng SQL thì vẫn phải giữ):
//  1. conversationId đến từ session đã serialize nên KHÔNG được tin: chỉ nhận đúng dạng GUID, tránh "../../x".
//  2. Biết id không có nghĩa là được xem: mỗi hội thoại ghi tên chủ, so với người ĐANG đăng nhập.
//  3. Ghi theo khoá và ghi qua file tạm: hai lượt cùng lúc không đè nhau, tắt máy giữa chừng không hỏng file.
// Kho giữ TOÀN BỘ lịch sử. reducer chỉ rút gọn bản gửi cho mô hình (cách rút gọn do nơi tạo agent chọn).
sealed class FileChatHistoryProvider(string folder, Func<ErpUser> signedIn, IChatReducer reducer) : ChatHistoryProvider
{
    // shortcut: khoá chỉ có tác dụng trong một tiến trình; chạy nhiều server thì chuyển sang SQL, unique (ConversationId, Seq).
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    private readonly ProviderSessionState<State> _sessionState = new(
        _ => new State { ConversationId = Guid.NewGuid().ToString("N") },
        stateKey: "FileChatHistory");

    public override IReadOnlyList<string> StateKeys => [_sessionState.StateKey];

    // Trước khi gọi mô hình: đọc lịch sử (ném lỗi nếu không phải chủ hội thoại)
    protected override async ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context, CancellationToken cancellationToken = default)
    {
        string path = PathOf(_sessionState.GetOrInitializeState(context.Session).ConversationId);
        Conversation conversation = await LoadAsync(path, cancellationToken);
        return await reducer.ReduceAsync(conversation.Messages, cancellationToken);
    }

    // Sau khi mô hình trả lời: ghi thêm tin của người dùng + toàn bộ tin agent sinh ra (gồm gọi tool)
    protected override async ValueTask StoreChatHistoryAsync(
        InvokedContext context, CancellationToken cancellationToken = default)
    {
        State state = _sessionState.GetOrInitializeState(context.Session);
        _sessionState.SaveState(context.Session, state); // để conversationId nằm trong session khi serialize
        string path = PathOf(state.ConversationId);

        SemaphoreSlim gate = Locks.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            Conversation conversation = await LoadAsync(path, cancellationToken);
            conversation.Messages.AddRange(context.RequestMessages); // base class đã lọc bỏ tin lấy từ lịch sử
            conversation.Messages.AddRange(context.ResponseMessages ?? []);

            Directory.CreateDirectory(folder);
            string temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(conversation, AIJsonUtilities.DefaultOptions), cancellationToken);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            gate.Release();
        }
    }

    private string PathOf(string conversationId) =>
        Guid.TryParseExact(conversationId, "N", out _)
            ? Path.Combine(folder, $"{conversationId}.json")
            : throw new InvalidDataException("conversationId trong session không hợp lệ.");

    private async Task<Conversation> LoadAsync(string path, CancellationToken cancellationToken)
    {
        string login = signedIn().Login;
        if (!File.Exists(path)) return new Conversation(login, []);

        Conversation conversation = JsonSerializer.Deserialize<Conversation>(
            await File.ReadAllTextAsync(path, cancellationToken), AIJsonUtilities.DefaultOptions)
            ?? throw new InvalidDataException("File lịch sử bị rỗng.");

        return conversation.Owner == login
            ? conversation
            : throw new UnauthorizedAccessException("Hội thoại này không thuộc về bạn.");
    }

    public sealed record Conversation(string Owner, List<ChatMessage> Messages);

    public sealed class State
    {
        public string ConversationId { get; set; } = "";
    }
}
