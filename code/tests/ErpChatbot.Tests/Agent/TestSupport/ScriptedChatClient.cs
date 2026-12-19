using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Tests.Agent.TestSupport;

// Mỗi lần GetStreamingResponseAsync lấy một "lượt" kịch bản; mỗi content là một update riêng,
// trừ khi OneUpdatePerTurn = true thì mọi content của lượt nằm trong MỘT update.
public sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<AIContent[]> _turns;

    public ScriptedChatClient(params AIContent[][] turns)
    {
        _turns = new Queue<AIContent[]>(turns);
    }

    public bool OneUpdatePerTurn { get; init; }
    public TimeSpan DelayBetweenUpdates { get; init; }
    public int ModelCalls { get; private set; }
    public List<IReadOnlyList<ChatMessage>> ReceivedMessages { get; } = new();
    public List<string?> ReceivedInstructions { get; } = new();

    public ChatClientMetadata Metadata => new("ScriptedChatClient");
    public void Dispose() { }
    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> chatMessages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => GetStreamingResponseAsync(chatMessages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> chatMessages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ModelCalls++;
        ReceivedMessages.Add(chatMessages.ToList());
        ReceivedInstructions.Add(options?.Instructions);
        AIContent[] turn = _turns.Count > 0 ? _turns.Dequeue() : [new TextContent("(hết kịch bản)")];

        var updates = new List<ChatResponseUpdate>();
        if (OneUpdatePerTurn)
        {
            var one = new ChatResponseUpdate(ChatRole.Assistant, "");
            foreach (var c in turn)
            {
                one.Contents.Add(c);
            }
            updates.Add(one);
        }
        else
        {
            foreach (var content in turn)
            {
                if (content is TextContent text)
                {
                    updates.Add(new ChatResponseUpdate(ChatRole.Assistant, text.Text));
                    continue;
                }

                var update = new ChatResponseUpdate(ChatRole.Assistant, "");
                update.Contents.Add(content);
                updates.Add(update);
            }
        }

        for (int i = 0; i < updates.Count; i++)
        {
            if (i > 0 && DelayBetweenUpdates > TimeSpan.Zero)
            {
                await Task.Delay(DelayBetweenUpdates, cancellationToken);
            }
            yield return updates[i];
        }
    }
}
