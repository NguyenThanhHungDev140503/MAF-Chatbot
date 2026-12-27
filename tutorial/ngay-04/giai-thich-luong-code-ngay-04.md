<style>
  @page { size: A4; margin: 20mm; @bottom-right { content: "Trang " counter(page) " / " counter(pages); font-size: 9pt; color: #666; } }
  .page-break { page-break-after: always; break-after: page; }
  .page-footer { display: flex; justify-content: space-between; font-size: 8.5pt; color: #888; border-top: 1px solid #e0e0e0; padding-top: 4px; margin-top: 24px; }
</style>

# Ngày 4 — Agent, phiên hội thoại và lịch sử trong chatbot ERP

> Đối chiếu source ngày 27/12/2026 (sau khi thêm tự động lưu, chưa commit). Tài liệu mô tả code, không khẳng định đã kiểm thử runtime trong lần viết này. Phần chính nói về ứng dụng `code/`; mục 7 phân biệt các bài học Ex1–Ex4. Số trang trong mục lục là **số phần in dự kiến**, trang thực tế tùy công cụ render và lượng nội dung.

## Mục lục

1. [Bức tranh tổng thể](#1-bức-tranh-tổng-thể) — phần in 1
2. [Một câu hỏi đi qua agent và session](#2-một-câu-hỏi-đi-qua-agent-và-session) — phần in 2
3. [Giới hạn lịch sử gửi cho model](#3-giới-hạn-lịch-sử-gửi-cho-model) — phần in 3
4. [Lưu tự động và mở lại hội thoại](#4-lưu-tự-động-và-mở-lại-hội-thoại) — phần in 4
5. [Xem lịch sử, tạo phiên mới và đổi người dùng](#5-xem-lịch-sử-tạo-phiên-mới-và-đổi-người-dùng) — phần in 5
6. [Ngữ cảnh người dùng và phân quyền](#6-ngữ-cảnh-người-dùng-và-phân-quyền) — phần in 6
7. [Bốn bài mẫu và giới hạn](#7-bốn-bài-mẫu-và-giới-hạn) — phần in 7
8. [Source mapping và cách kiểm tra](#8-source-mapping-và-cách-kiểm-tra) — phần in 8

## 1. Bức tranh tổng thể

**Vấn đề:** Câu hỏi sau cần dùng thông tin của câu trước. Khi đóng ứng dụng, trạng thái trong bộ nhớ mất nếu chưa được lưu. Ngày 4 nối ba việc: giữ phiên, chọn lịch sử gửi cho model và lưu/khôi phục theo người dùng.

**Ví dụ:** Nhân viên hỏi “Tồn SP-001?” rồi hỏi “Mã đó tên gì?”. Hai lượt dùng cùng session; nội dung phản hồi vẫn phụ thuộc model và dữ liệu tool, không có bảo đảm model luôn hiểu đúng.

```mermaid
flowchart LR
    U[Người dùng CLI] --> C[CliChatLoop / CommandHandler]
    C -->|Câu hỏi| S[ErpAgentService]
    C -->|load / history| CMD[ConversationCommands]
    CMD --> S
    S --> A[AIAgent + AgentSession]
    A --> H[History provider: lọc khi gửi]
    A --> P[Ngữ cảnh user hiện tại]
    A --> T[Tool + guard]
    S -->|serialize / deserialize| F[FileConversationStore]
    F --> D[(conversations / username / id.json)]
```

**Phân biệt:** `AIAgent` là cấu hình và hành vi trợ lý; `AgentSession` chứa trạng thái cuộc nói chuyện; `IConversationStore` cất bản serialized sau mỗi vòng chạy xong. Với cấu hình mặc định, provider lịch sử nằm trong session. Giống một nhân viên dùng sổ nháp cho ca đang làm và cất sổ vào tủ ngay sau mỗi câu trả lời.

<div class="page-footer"><span>Ngày 4 — Luồng hội thoại ERP</span><span>Phần 1</span></div><div class="page-break"></div>

## 2. Một câu hỏi đi qua agent và session

**Vấn đề:** Tạo agent có tool và instructions một lần, sau đó cho các lượt chat dùng cùng trạng thái.

```mermaid
sequenceDiagram
    participant U as Người dùng
    participant C as CliChatLoop
    participant S as ErpAgentService
    participant A as AIAgent
    U->>C: Nhập câu hỏi
    C->>S: RunStreamingAsync(input, approvalHandler)
    S->>A: Tạo session nếu chưa có
    S->>A: RunStreamingAsync(input, session)
    A-->>S: Text / tool / yêu cầu duyệt
    S-->>C: Event để hiển thị
    C-->>U: Chữ, thông tin tool, hỏi duyệt nếu cần
```

`Program.cs:76-90` đăng ký provider ngữ cảnh, pipeline, store, agent service và các lệnh. `AgentPipeline.Build` cấu hình agent; `ErpAgentService` giữ `_agent` và `_conversation` theo instance của service.

```csharp
// code/src/ErpChatbot.Agent/Services/AgentPipeline.cs:39-46
var builder = clientWithFunctions.AsAIAgent(new ChatClientAgentOptions
{
    Id = "erp-assistant",   // cố định để log và session khớp nhau giữa các lần chạy
    Name = options.Value.AssistantName,
    ChatOptions = new ChatOptions { Instructions = options.Value.Instructions, Tools = catalog.Tools },
    AIContextProviders = contextProviders?.ToList(),
    ChatHistoryProvider = historyProvider ?? DefaultHistory(),
}).AsBuilder();
```

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:42-55
if (string.IsNullOrWhiteSpace(userPrompt))
{
    yield break;
}

_conversation ??= new Conversation(_agent, await _agent.CreateSessionAsync(cancellationToken), CurrentOwner, Guid.NewGuid().ToString("N"));
var conversation = _conversation;
if (conversation.Owner != CurrentOwner)
{
    throw new InvalidOperationException("Đã đổi người dùng: hãy bắt đầu hội thoại mới trước khi hỏi tiếp.");
}

conversation.NameAfter(userPrompt);
var session = conversation.Session;
```

Sau đó `ErpAgentService.cs:67-158` gọi stream với session; nếu có yêu cầu duyệt, `ApprovalGate` nhận quyết định và agent chạy tiếp với phản hồi duyệt **trong cùng session**. `CliRunner.cs:120-163` phân biệt lệnh và câu hỏi, hiển thị các event.

```mermaid
flowchart TD
    Q[Câu hỏi] --> E{Rỗng?}
    E -->|Có| End[Kết thúc]
    E -->|Không| S{Đã có session?}
    S -->|Không| New[Tạo session]
    S -->|Có| Run[Chạy agent với session]
    New --> Run
    Run --> Approval{Cần duyệt tool?}
    Approval -->|Có| Reply[Nhận quyết định và chạy tiếp]
    Reply --> Run
    Approval -->|Không| Done[Trả sự kiện hoàn tất]
```

Không mặc định tạo session mới cho mỗi câu; `/new`, `/reset` hoặc đổi user mới tạo lại. Cơ chế này không tự biến service instance thành giải pháp an toàn cho nhiều người dùng đồng thời.

<div class="page-footer"><span>Ngày 4 — Luồng hội thoại ERP</span><span>Phần 2</span></div><div class="page-break"></div>

## 3. Giới hạn lịch sử gửi cho model

**Vấn đề:** Hội thoại dài tăng lượng dữ liệu gửi cho model. Nếu cắt giữa lời gọi tool và phản hồi duyệt, một lượt có thể thiếu ngữ cảnh thực thi.

```mermaid
flowchart LR
    Session[Lịch sử trong session] --> Provider[DefaultHistory]
    Provider --> Check{MaxHistoryTurns > 0?}
    Check -->|Có| Window[LastTurns: lấy N lượt cuối]
    Check -->|Không| All[Không lọc]
    Window --> Model[Model]
    All --> Model
    Session --> Save[Serialize: lưu session]
```

```csharp
// code/src/ErpChatbot.Agent/Services/AgentPipeline.cs:57-64
private InMemoryChatHistoryProvider DefaultHistory()
{
    var maxTurns = options.Value.MaxHistoryTurns;
    return new InMemoryChatHistoryProvider(new InMemoryChatHistoryProviderOptions
    {
        ProvideOutputMessageFilter = maxTurns > 0 ? history => HistoryWindow.LastTurns(history, maxTurns) : null,
    });
}
```

```csharp
// code/src/ErpChatbot.Agent/Context/HistoryWindow.cs:10-18
public static IEnumerable<ChatMessage> LastTurns(IEnumerable<ChatMessage> history, int maxTurns)
{
    var messages = history.ToList();
    var turnStarts = Enumerable.Range(0, messages.Count)
        .Where(i => messages[i].Role == ChatRole.User && messages[i].Contents.OfType<TextContent>().Any())
        .ToList();

    return turnStarts.Count <= maxTurns ? messages : messages.Skip(turnStarts[^maxTurns]);
}
```

Một lượt mới được nhận diện bởi tin `User` có `TextContent`. Phản hồi duyệt dùng nội dung approval, không được tính là một lượt chữ mới trong luồng này. Khi vượt giới hạn, bộ lọc bắt đầu từ lượt thứ N tính ngược, giữ các tin tiếp theo của lượt đó. Mặc định `Erp:MaxHistoryTurns = 20`; đặt `0` để không áp dụng bộ lọc (`ErpOptions.cs:11`, `appsettings.json:23`).

| Lịch sử | Giới hạn | Model nhận |
|---|---:|---|
| 2 lượt chữ | 2 | Cả 2 lượt |
| 3 lượt chữ, lượt 3 có duyệt | 2 | Lượt 2 và lượt 3 cùng các tin tiếp theo |
| 3 lượt chữ | 0 | Không lọc bởi cơ chế này |

Đây là **cửa sổ khi gửi**, không phải xóa lịch sử lưu. Như che bớt các trang cũ khi đưa sổ cho người đọc, còn cuốn sổ trong session vẫn giữ lại. Kiểm thử liên quan: `ConversationTests.cs:138` cho trường hợp hai lần duyệt trong một lượt.

<div class="page-footer"><span>Ngày 4 — Luồng hội thoại ERP</span><span>Phần 3</span></div><div class="page-break"></div>

## 4. Lưu tự động và mở lại hội thoại

**Vấn đề:** Bộ nhớ mất khi tắt chương trình. Người dùng không nên phải nhớ bấm lưu, nên ứng dụng tự lưu sau mỗi vòng model trả lời xong.

**Ví dụ:** giống soạn thảo trực tuyến: gõ tới đâu lưu tới đó, lần sau chọn tài liệu trong danh sách.

```mermaid
sequenceDiagram
    participant U as Người dùng
    participant S as ErpAgentService
    participant C as Conversation
    participant F as FileConversationStore
    U->>S: Câu hỏi
    S->>C: Tạo ở lượt đầu (chủ, id, tiêu đề)
    S->>C: Mỗi vòng chạy xong: SaveAsync
    C->>F: SaveAsync(chủ, id + tiêu đề + session)
    U->>S: /load rồi /load 1
    S->>F: ListAsync(chủ), LoadAsync(chủ, id)
    S->>S: DeserializeSessionAsync, thay hội thoại hiện tại
```

```csharp
// code/src/ErpChatbot.Agent/Services/Conversation.cs:71-75
public async Task SaveAsync(IConversationStore store, CancellationToken cancellationToken)
{
    JsonElement state = await agent.SerializeSessionAsync(session, cancellationToken: cancellationToken);
    await store.SaveAsync(owner, new SavedConversation(id, _title ?? "(chưa đặt tên)", DateTimeOffset.Now, state.GetRawText()), cancellationToken);
}
```

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:199-211
private async Task<bool> TrySaveAsync(Conversation conversation)
{
    try
    {
        await conversation.SaveAsync(_conversations, CancellationToken.None);
        return true;
    }
    catch (Exception ex)
    {
        _logger?.LogError(ex, "Không lưu được hội thoại");
        return false;
    }
}
```

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:175-191
public Task<IReadOnlyList<ConversationSummary>> ListConversationsAsync(CancellationToken cancellationToken = default) =>
    _conversations.ListAsync(CurrentOwner, cancellationToken);

public async Task<bool> OpenConversationAsync(string id, CancellationToken cancellationToken = default)
{
    var owner = CurrentOwner;
    var saved = await _conversations.LoadAsync(owner, id, cancellationToken);
    if (saved is null)
    {
        return false;
    }

    using var document = JsonDocument.Parse(saved.State);
    var session = await _agent.DeserializeSessionAsync(document.RootElement, cancellationToken: cancellationToken);
    _conversation = new Conversation(_agent, session, owner, id, saved.Title);
    return true;
}
```

- Lưu hỏng không làm mất câu trả lời: giao diện nhận `ConversationNotSavedEvent` và in cảnh báo.
- Vòng duyệt bị ngắt (Ctrl+C, mất mạng) được ghi bù vào lịch sử bằng `Conversation.RecordInterruptedApproval` trước khi lưu, để lượt sau model không tưởng phiếu bị từ chối.
- File nằm ở `conversations/<chủ>/<id>.json`; trên Linux thư mục chỉ chủ máy đọc được (`FileConversationStore.cs`).

| Lệnh | Kết quả |
|---|---|
| `/load` | Danh sách hội thoại của người đang đăng nhập, mới nhất trước |
| `/load 1` | Mở hội thoại số 1 trong danh sách vừa in |
| `/new`, `/reset` | Bắt đầu hội thoại mới; bản cũ vẫn còn trong danh sách |

Lệnh `/save` đã bỏ. Khởi động chương trình luôn là hội thoại mới.

<div class="page-footer"><span>Ngày 4 — Luồng hội thoại ERP</span><span>Phần 4</span></div><div class="page-break"></div>

## 5. Xem lịch sử, tạo phiên mới và đổi người dùng

**Vấn đề:** Cần xem lại nội dung đã trao đổi, bắt đầu lại và không tiếp tục dùng session của người trước khi đổi tài khoản mẫu.

```mermaid
flowchart TD
    Command[Lệnh CLI] --> Choice{Lệnh nào?}
    Choice -->|history| Read[GetHistory từ hội thoại hiện tại]
    Read --> Filter[Bỏ role Tool; mô tả text và tên function]
    Filter --> Print[In các mục còn nội dung]
    Choice -->|new / reset| Reset[Build lại agent, bỏ hội thoại hiện tại]
    Choice -->|user| Switch[SwitchUser thành công]
    Switch --> Reset
```

```csharp
// code/src/ErpChatbot.Agent/Services/Conversation.cs:22-38
public IReadOnlyList<HistoryEntry> History
{
    get
    {
        if (!session.TryGetInMemoryChatHistory(out var messages))
        {
            return [];
        }

        // Bỏ tin "tool": kết quả thô có thể chứa dữ liệu hoặc lỗi không dành cho người xem.
        return messages
            .Where(m => m.Role != ChatRole.Tool)
            .Select(m => new HistoryEntry(m.Role.Value, string.Join(" ", m.Contents.Select(Describe).Where(t => t.Length > 0))))
            .Where(entry => entry.Text.Length > 0)
            .ToList();
    }
}
```

```csharp
// code/src/ErpChatbot.Agent/Services/Conversation.cs:77-82
private static string Describe(AIContent content) => content switch
{
    TextContent text => text.Text,
    FunctionCallContent call => $"[gọi {call.Name}]",
    _ => "",
};
```

`/history` chỉ là **màn hình trình bày đã lọc**, không phải toàn bộ dữ liệu trong file session; chữ trả lời của assistant vẫn có thể chứa dữ liệu nghiệp vụ. Nếu session chưa có hoặc không hỗ trợ lấy lịch sử in-memory, kết quả rỗng. `/new` và `/reset` gọi `ResetSessionAsync` (`CliCommands.cs:24-34`, `ErpAgentService.cs:168-173`); thống kê `_stats` không được tạo lại. `/user` đổi user rồi reset session (`CliCommands.cs:60-77`); hội thoại cũ đã được lưu từ trước nên không mất. Nếu đổi user mà chưa reset, lượt chat bị từ chối.

<div class="page-footer"><span>Ngày 4 — Luồng hội thoại ERP</span><span>Phần 5</span></div><div class="page-break"></div>

## 6. Ngữ cảnh người dùng và phân quyền

**Vấn đề:** Model cần biết đang trò chuyện với ai, nhưng lời dặn cho model không thể thay thế kiểm quyền trong code.

```mermaid
sequenceDiagram
    participant S as Agent / session
    participant P as ErpUserContextProvider
    participant U as IUserContext
    participant M as Model
    participant G as PermissionGuard
    S->>P: Yêu cầu ngữ cảnh lượt gọi
    P->>U: CurrentUser
    P-->>S: Tên, vai trò, ngày hiện tại
    S->>M: Instructions + ngữ cảnh + lịch sử được chọn
    M-->>G: Đề nghị gọi tool
    G->>U: Kiểm tra quyền hiện tại
    G-->>S: Cho phép hoặc từ chối
```

```csharp
// code/src/ErpChatbot.Agent/Context/ErpUserContextProvider.cs:10-18
protected override ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
{
    var user = userContext.CurrentUser;
    var roles = string.Join(", ", user.Roles.Select(r => r.Description));
    return new(new AIContext
    {
        Instructions = $"Người dùng hiện tại: {user.FullName} ({roles}). Hôm nay là {DateTime.Now:dd/MM/yyyy}.",
    });
}
```

```mermaid
flowchart TD
    Request[Model yêu cầu tool] --> Guard{PermissionGuard kiểm quyền}
    Guard -->|Đủ| Next[Tiếp tục chuỗi guard và tool]
    Guard -->|Thiếu| Deny[Từ chối theo kết quả guard]
```

Provider đọc `CurrentUser` khi tạo ngữ cảnh; chủ lưu/mở cũng lấy từ `CurrentUser.Username`, không lấy từ câu hỏi. CLI hiện dùng `UserContext` mẫu và `InMemoryErpDataService` (`Program.cs:43,53-54`), do đó không được diễn giải thành xác thực ERP thật. Ngữ cảnh giống bảng tên cho người đối thoại; guard là người kiểm thẻ ở cửa.

<div class="page-footer"><span>Ngày 4 — Luồng hội thoại ERP</span><span>Phần 6</span></div><div class="page-break"></div>

## 7. Bốn bài mẫu và giới hạn

**Vấn đề:** PDF và bài tập trình bày nhiều cách lưu lịch sử; cần tránh nhầm chúng với cách ứng dụng thật đang chạy.

```mermaid
flowchart LR
    Ex1[Ex1: agent và session] --> Ex2[Ex2: serialize session + compaction]
    Ex2 --> Ex3[Ex3: history provider ngoài]
    Ex1 --> Ex4[Ex4: đánh giá model và tool]
    Ex2 -. Khác triển khai .-> App[Ứng dụng code/: history window + file session]
    Ex3 -. Ví dụ kho ngoài .-> App
```

| Bài | Luồng và điểm cần nhớ | Nguồn |
|---|---|---|
| Ex1 | So sánh không/có session; `RunAsync`, streaming và response | `tutorial/ngay-04/ngay-04/Ex1/Program.cs:40-76` |
| Ex2 | Chat console, save/load session; dùng `CompactionProvider` cho bài mẫu | `Ex2/Program.cs:43-48,85-104` |
| Ex3 | History provider file riêng, session giữ định danh; context và kiểm tra chủ | `Ex3/Program.cs:31-47,54-77`, `FileChatHistoryProvider.cs` |
| Ex4 | Chạy câu hỏi và chấm tool/số liệu; mỗi case tạo session riêng | `Ex4/Program.cs:45-58`, `Ex4/Grading.cs` |

Ứng dụng thật dùng `HistoryWindow`, không dùng `CompactionProvider` mặc định. Báo cáo ngày 11/12 ghi nhận lựa chọn này sau lỗi với nhiều lần duyệt; đó là kết quả lịch sử, chưa chạy lại trong lần viết này. PDF cũng có bảng số liệu mô phỏng, không dùng làm benchmark model thật. Xem `BAO-CAO-sua-ngay-04.md` phần đính chính.

**Giới hạn hiện tại:** file hội thoại không mã hóa; đường dẫn mặc định là `conversations` tương đối với working directory. Dữ liệu serialized có thể chứa tin gọi tool và kết quả tool. Lưu file đơn máy chưa giải quyết xác thực, tenant, phân quyền file, đồng bộ nhiều server hoặc đồng thời nhiều request. Hai cửa sổ cùng mở một hội thoại thì ai lưu sau thắng; hội thoại cũ chưa tự xóa; `/load` sai số không đổi hội thoại hiện tại.

<div class="page-footer"><span>Ngày 4 — Luồng hội thoại ERP</span><span>Phần 7</span></div><div class="page-break"></div>

## 8. Source mapping và cách kiểm tra

| File | Vai trò |
|---|---|
| `code/src/ErpChatbot.Cli/Program.cs:52-91` | Lắp user mẫu, provider, store, service và lệnh |
| `code/src/ErpChatbot.Cli/CliRunner.cs:77-99,120-163` | Phân tuyến input, stream câu trả lời |
| `code/src/ErpChatbot.Cli/ConversationCommands.cs` | `/load`, `/history` |
| `code/src/ErpChatbot.Cli/CliCommands.cs:24-34,54-77` | `/new`, `/reset`, đổi user |
| `code/src/ErpChatbot.Agent/Services/AgentPipeline.cs:21-64` | Lắp agent và history provider |
| `code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:42-214` | Stream, tự lưu, danh sách/mở lại |
| `code/src/ErpChatbot.Agent/Services/Conversation.cs` | Chủ, tiêu đề, ghi bù, lưu, lịch sử |
| `code/src/ErpChatbot.Agent/Context/HistoryWindow.cs:10-17` | Chọn các lượt gần nhất |
| `code/src/ErpChatbot.Agent/Context/ErpUserContextProvider.cs:8-18` | Đưa user và ngày vào ngữ cảnh |
| `code/src/ErpChatbot.Infrastructure/Services/FileConversationStore.cs` | Lưu file theo owner và kiểm tên |
| `code/src/ErpChatbot.Core/Interfaces/IConversationStore.cs` | Hợp đồng lưu/mở/liệt kê |
| `code/tests/ErpChatbot.Tests/Agent/ConversationTests.cs` | Kiểm thử luồng session và lịch sử |
| `code/tests/ErpChatbot.Tests/Infrastructure/FileConversationStoreTests.cs` | Kiểm thử store |
| `code/tests/ErpChatbot.Tests/Cli/ConversationCommandTests.cs` | Kiểm thử lệnh CLI |

**Tự trace:** đặt breakpoint tại `CliChatLoop.ProcessLineAsync`, `ErpAgentService.RunStreamingAsync`, `HistoryWindow.LastTurns`, `Conversation.SaveAsync` và `FileConversationStore.PathOf`; hỏi hai lượt, `/new`, `/load`, `/load 1`, `/history`. Thử thêm `/user accountant_user` rồi `/load` để quan sát phạm vi owner trong dữ liệu mẫu. Cần Ollama và model được cấu hình cho bước hỏi thật.

**Kiểm thử:** có thể chạy `dotnet test code/ErpChatbot.sln`; kết quả phải lấy từ lần chạy thực tế, không suy ra từ các báo cáo cũ. Các test tương tác với Ollama có thể được bỏ qua tùy cấu hình.

<div class="page-footer"><span>Ngày 4 — Luồng hội thoại ERP</span><span>Phần 8</span></div>
