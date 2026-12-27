# Thiết kế: Tự động lưu hội thoại (CLI bây giờ, web sau này)

- **Ngày**: 2026-12-27
- **Trạng thái**: ĐÃ LÀM ngày 2026-12-27 (chưa commit). §8 theo đề xuất: bỏ `/save`, chưa tự xoá. Số dòng ở §1 và mô tả "hiện tại" là trước khi sửa, tại commit `aa56032`.
- **Mục tiêu một câu**: người dùng chỉ việc chat; hội thoại tự được lưu, và mở lại được theo danh sách.

## 0. Từ vựng

| Từ | Nghĩa dễ hiểu | Trong dự án |
|---|---|---|
| **Khối** (module) | Phần code có mặt tiền và ruột | `Conversation` (mới) |
| **Mặt tiền** (interface) | Mọi điều người gọi phải biết để dùng đúng | `IErpAgentService` |
| **Chỗ cắm** (seam) | Nơi đổi được hành vi mà không sửa tại đó | `IConversationStore` |
| **Thứ cắm** (adapter) | Thứ cụ thể cắm vào chỗ cắm | `FileConversationStore`, sau này là bản SQL |
| **Sâu** (deep) | Mặt tiền nhỏ, ruột làm được nhiều việc | Gọi chat là đã tự lưu |

Ví dụ đời thường: hiện nay giống Word đời cũ, quên bấm Lưu là mất bài. Ta chuyển sang kiểu Google Docs: gõ là lưu.

## 1. Code hiện tại chạy thế nào

1. Người dùng gõ câu hỏi. `ErpAgentService.cs:43` tạo session (hộp chứa hội thoại) trong RAM nếu chưa có.
2. Vòng lặp `:55-119` gọi agent. Mỗi lần gọi là một **vòng**. Tool ghi dữ liệu cần hỏi y/n, nên một lượt chat có thể có nhiều vòng.
3. Mỗi vòng chạy **thành công** thì MAF mới thêm tin nhắn vào lịch sử trong session.
4. Chỉ khi gõ `/save ca-sang`, `:135` mới ghi session ra `conversations/sales_user/ca-sang.json`.

Ví dụ: hỏi 10 câu rồi đóng cửa sổ mà quên `/save` thì mất cả 10 câu.

## 2. Kết quả nghiên cứu

| Nguồn | Cách làm | Ta học gì |
|---|---|---|
| Claude Code | "Sessions are saved continuously to local transcript files as you work"; lưu ở `~/.claude/projects/`; `--continue` mở phiên gần nhất, `--resume` mở danh sách; `/clear` vẫn giữ phiên cũ | Tự lưu, tự đặt tiêu đề, chọn từ danh sách |
| Codex CLI | Cũng lưu file trên máy (`~/.codex/sessions/năm/tháng/ngày/`, thấy trực tiếp trên máy này); `codex resume` (nguồn bên thứ ba, chưa đọc được trang chính thức) | Cùng một kiểu |
| Microsoft (MAF) | "Persist the full session object, not only message text"; phải gắn session với người dùng/tenant đã xác thực trước khi cho mở lại | Giữ cách serialize cả session; khoá luôn có chủ sở hữu |
| Endpoint AG-UI của MAF (web) | Lấy session theo id, chạy, **lưu sau khi stream xong** | Web đi đúng luồng này, chỉ khác kho lưu |

**Sửa một hiểu lầm:** Claude Code lưu hội thoại **trên máy người dùng**, không phải trên server. Trợ lý ERP bản web thì nên lưu ở server, vì người dùng đổi máy và công ty cần kiểm soát dữ liệu.

Claude Code cũng cảnh báo: mở cùng một phiên ở hai cửa sổ thì có thể mất tin nhắn. Ta sẽ gặp đúng vấn đề này khi làm web (§7).

Nguồn: [Claude Code sessions](https://code.claude.com/docs/en/sessions.md), [MAF storage](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/conversations/storage), [mẫu lưu lịch sử MAF](https://devblogs.microsoft.com/agent-framework/chat-history-storage-patterns-in-microsoft-agent-framework), [mã nguồn AG-UI](https://github.com/microsoft/agent-framework/blob/main/dotnet/src/Microsoft.Agents.AI.Hosting.AGUI.AspNetCore/AGUIEndpointRouteBuilderExtensions.cs), [ADR 0022](https://github.com/microsoft/agent-framework/blob/main/docs/decisions/0022-chat-history-persistence-consistency.md).

## 3. Lỗi có sẵn phải sửa cùng lúc (đo thật)

Tôi cho lượt chat bị ngắt ở ba chỗ, rồi xem model nhận được gì ở lượt sau:

| Ca | Bị ngắt khi | Lượt sau model thấy | Đánh giá |
|---|---|---|---|
| A | Đang in chữ | Không có câu bị hủy | Ổn |
| B | **Phiếu mua đã tạo xong**, rồi mất mạng | "Tool call invocation was **rejected** by the approver" | **Sai sự thật** |
| C | Đang chờ gõ y/n | "rejected by the approver" | Đúng: phiếu chưa tạo |

Ca B từng bước:
1. Gõ "mua 5 SP-003", bấm `y`. ERP tạo phiếu thật.
2. Mạng tới Ollama rớt. Vòng này lỗi nên MAF không lưu câu trả lời duyệt lẫn kết quả tool.
3. Hỏi "xong chưa?". Model được báo là phiếu bị từ chối. Người dùng dễ đặt lại, thành **hai phiếu**.

Lỗi này đang có sẵn trong RAM. Tự động lưu mà không sửa thì điều sai còn nằm lại trên đĩa.

**Cách sửa đã thử:** khi một vòng duyệt bị ngắt, tự ghi bù câu trả lời duyệt, lời gọi tool và kết quả đã thấy trên stream. Kết quả đo: lượt sau model nhận đúng `{"requestId":"PR-2723", ...}`, kể cả sau khi lưu và mở lại; toàn bộ 215 test vẫn pass (2 test cần Ollama thật được bỏ qua).

**Cách đã loại:** bật `RequirePerServiceCallChatHistoryPersistence` có sẵn của MAF. Với pipeline hiện tại nó làm hỏng 13 test và ca B vẫn sai.

## 4. Ba phương án mặt tiền

| | A. Tự lưu bên trong service (**chọn**) | B. Service không giữ trạng thái | C. Dùng `AgentSessionStore` của MAF |
|---|---|---|---|
| Người gọi viết | `RunStreamingAsync(câu hỏi)` | `RunStreamingAsync(id, câu hỏi)` | Tự lấy session, chạy, rồi lưu |
| Độ sâu | Cao: không ai phải nhớ lưu | Cao | Thấp: mỗi nơi gọi phải lưu đúng lúc |
| Chỗ phải sửa | Service, store, lệnh CLI | Thêm toàn bộ nơi gọi và test | Thêm phụ thuộc AI vào Infrastructure |
| Thiếu gì | Không | Đọc kho mỗi lượt, kể cả CLI | Không có hàm liệt kê, tiêu đề, chống ghi đè |

**Chọn A.** Web vẫn dùng được: mỗi request tạo một scope (một bộ đồ dùng riêng cho request), gọi `OpenConversationAsync(id)` rồi `RunStreamingAsync`. `AgentSessionStore` đã có trong bản 1.28.0 nhưng chỉ có lấy/lưu/xoá; khi nào dùng endpoint dựng sẵn của MAF thì viết một lớp nối sang `IConversationStore`.

## 5. Thiết kế

```
CLI (hoặc web sau này)
   │  IErpAgentService: chat, danh sách, mở, tạo mới
   ▼
ErpAgentService ── lo MỘT LƯỢT: stream, duyệt, thống kê
   │
   ▼
Conversation (mới, internal) ── lo TRÍ NHỚ: session, chủ, tiêu đề, ghi bù, lưu
   │  IConversationStore (chỗ cắm)
   ▼
FileConversationStore (nay)  |  bản SQL (khi làm web)
```

### 5.1. `IConversationStore` (Core)

```csharp
public sealed record ConversationSummary(string Id, string Title, DateTimeOffset UpdatedAt);

// State là chuỗi đóng kín do MAF tạo: kho chỉ cất và trả, không đọc bên trong.
public sealed record SavedConversation(string Id, string Title, DateTimeOffset UpdatedAt, string State);

public interface IConversationStore
{
    Task SaveAsync(string owner, SavedConversation conversation, CancellationToken cancellationToken = default);
    Task<SavedConversation?> LoadAsync(string owner, string id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConversationSummary>> ListAsync(string owner, CancellationToken cancellationToken = default); // mới nhất trước
}
```

Giữ nguyên hai luật cũ: khoá luôn có `owner`, và tên lạ như `../x` bị chặn. Chỗ cắm này là thật vì sẽ có hai thứ cắm: file và SQL.

### 5.2. `IErpAgentService` (Core)

```csharp
IAsyncEnumerable<AgentResponseEvent> RunStreamingAsync(...);        // chữ ký cũ, nay tự lưu
Task ResetSessionAsync();                                          // bắt đầu hội thoại mới, bản cũ vẫn còn trong kho
Task<IReadOnlyList<ConversationSummary>> ListConversationsAsync(CancellationToken ct = default);
Task<bool> OpenConversationAsync(string id, CancellationToken ct = default);   // thay LoadConversationAsync
IReadOnlyList<HistoryEntry> GetHistory();
SessionStats GetStats();
```

`SaveConversationAsync` bị xoá: không ai cần nhớ lưu nữa.

Điều người gọi cần biết:
- Hội thoại chỉ xuất hiện trong kho sau vòng thành công đầu tiên. Gõ `/new` nhiều lần không sinh file rỗng.
- Lưu hỏng **không** làm mất câu trả lời. Service phát `ConversationNotSavedEvent` để giao diện báo; lần lưu sau ghi lại toàn bộ.
- `OpenConversationAsync` trả `false` hoặc ném lỗi thì hội thoại hiện tại giữ nguyên.
- Đổi người dùng mà chưa `ResetSessionAsync` thì lượt chat bị từ chối. Chủ được ghi lúc **tạo** hội thoại, không đọc lại lúc lưu, nên dữ liệu người này không rơi vào thư mục người kia.

### 5.3. `Conversation` (Agent, internal, không có interface)

```csharp
internal sealed class Conversation
{
    public string Owner { get; }
    public AgentSession Session { get; }
    public IReadOnlyList<HistoryEntry> History { get; }                 // chuyển từ GetHistory

    // Vòng duyệt bị ngắt: ghi lại điều đã thật sự xảy ra (§3, ca B).
    public void RecordInterruptedApproval(ChatMessage answers, IReadOnlyDictionary<string, FunctionResultContent> seenResults);

    public Task SaveAsync(CancellationToken cancellationToken);         // serialize + tiêu đề + gọi kho
}
```

- **Phép thử xoá:** bỏ khối này thì chủ sở hữu, tiêu đề, ghi bù và serialize tràn hết vào `ErpAgentService`, vốn đã lo stream và duyệt. Vậy nó đáng có.
- **Không tạo interface** vì chỉ có một bản. Test đi qua `IErpAgentService`.
- **Id:** `Guid` dạng `N`, không đoán được và hợp luật tên file.
- **Tiêu đề:** câu hỏi đầu tiên, cắt 60 ký tự. Không gọi model để đặt tên.

### 5.4. Lưu lúc nào

Lưu **sau mỗi vòng thành công**, vì đó là lúc duy nhất MAF đổi lịch sử, và **sau khi ghi bù**.

```csharp
var seenResults = new Dictionary<string, FunctionResultContent>();
var finished = false;
try
{
    await foreach (var update in responseStream) { /* như cũ, thêm: nhớ FunctionResultContent vào seenResults */ }
    finished = true;
}
finally
{
    // Ctrl+C, mất mạng, hoặc trình duyệt đóng giữa chừng đều đi qua đây.
    if (!finished && currentInput is ChatMessage answers)
    {
        _conversation.RecordInterruptedApproval(answers, seenResults);
        await TrySaveAsync();   // không ném lỗi, để không che lỗi gốc
    }
}

if (!await TrySaveAsync()) yield return new ConversationNotSavedEvent();
```

- `TrySaveAsync` dùng `CancellationToken.None`: bấm Ctrl+C không được làm hỏng việc lưu. Lỗi được ghi log.
- Tool đã duyệt nhưng **chưa thấy kết quả** thì ghi: "Không rõ kết quả, hãy kiểm tra trong ERP trước khi làm lại". Không đoán là thành công hay thất bại.
- Tool bị người dùng từ chối thì ghi đúng lý do từ chối.

Ví dụ một lượt "mua 5 SP-003": vòng 1 model xin duyệt → lưu; bấm `y`; vòng 2 tạo phiếu và trả lời → lưu. Mất mạng giữa vòng 2 → ghi bù `PR-2723` → lưu.

### 5.5. CLI

| Lệnh | Hành vi |
|---|---|
| `/load` | In danh sách: `1. Tồn kho SP-001 còn bao nhiêu? (27/12 10:15)` |
| `/load 1` | Mở hội thoại số 1 trong danh sách vừa in |
| `/new`, `/reset` | Bắt đầu hội thoại mới. Sửa câu "Đã xoá lịch sử", vì bản cũ vẫn còn trong `/load` |
| `/save` | Bỏ |

Khởi động luôn mở hội thoại **mới**, giống Claude Code. Tự mở phiên cũ dễ làm lẫn ngữ cảnh.

### 5.6. `FileConversationStore`

- File `<thư mục>/<chủ>/<id>.json` chứa `Id`, `Title`, `UpdatedAt`, `State`. Giữ cách ghi file tạm rồi đổi tên.
- `ListAsync` đọc từng file rồi sắp xếp; file hỏng hoặc sai khuôn thì bỏ qua, không làm hỏng cả danh sách.
- `shortcut:` đọc cả file chỉ để lấy tiêu đề; đổi sang SQL khi mỗi người có hàng trăm hội thoại.
- Trên Linux tạo thư mục với quyền chỉ chủ máy đọc được (`0700`): nay **mọi** hội thoại đều nằm trên đĩa, gồm cả kết quả công nợ.
- Không cần chuyển đổi file cũ: không tìm thấy thư mục `conversations` nào trong dự án.

## 6. Kế hoạch làm và kiểm thử

Mỗi bước viết test trước. Test đi qua mặt tiền, dùng `ScriptedChatClient` nên không cần Ollama.

1. **[ĐÃ XONG] Sửa ca B trước**, độc lập với tự lưu. Test: `InterruptedApprovalTests`. Hàm `RecordInterruptedApproval` đang nằm trong `ErpAgentService`, sẽ chuyển sang `Conversation` ở bước 3.
   - Mất mạng sau khi tạo phiếu: lượt sau model thấy đúng mã phiếu.
   - Ngắt khi tool đang chạy: model thấy "Không rõ kết quả".
   - Vòng có hai phiếu, một duyệt một từ chối: ghi đúng từng phiếu.
2. **Đổi `IConversationStore` và bản file.**
   - Lưu rồi mở; danh sách mới nhất trước; không thấy hội thoại người khác; bỏ qua file hỏng; các ca `../x` cũ vẫn bị chặn.
3. **Thêm `Conversation`, nối tự lưu.**
   - Chat xong rồi dựng service mới, mở lại được mà không gọi lưu.
   - Kho ném lỗi: vẫn có câu trả lời và có `ConversationNotSavedEvent`.
   - Đổi người dùng mà chưa reset: bị từ chối, không ghi file.
4. **Lệnh CLI, `Program.cs`, tài liệu Ngày 4** (`tutorial/ngay-04/giai-thich-luong-code-ngay-04.md` đang mô tả `/save`).

File bị ảnh hưởng: `IConversationStore`, `IErpAgentService`, `AgentEvents`, `ErpAgentService`, `Conversation` (mới), `FileConversationStore`, `ConversationCommands`, `CliCommands`, `CliRunner`, `Program`; test `ConversationTests`, `FileConversationStoreTests`, `ConversationCommandTests`, và bốn bản giả `IErpAgentService` trong `CliCommandTests`, `CliChatLoopTests`, `CliCommandHandlerTests`.

## 7. Để dành cho giai đoạn web

| Việc | Vì sao chưa làm | Khi nào phải làm |
|---|---|---|
| Kho SQL trên server | Chưa có web, chưa chọn database | Trước khi có người dùng web đầu tiên |
| Chống hai tab ghi đè nhau (số phiên bản, sai thì từ chối ghi) | CLI luôn mở phiên mới nên hiếm gặp; hiện tại ai lưu sau thì thắng | Cùng lúc với kho SQL |
| Chủ sở hữu gồm cả tenant, lấy từ đăng nhập | Hiện chỉ có user mẫu | Khi có đăng nhập thật |
| Duyệt y/n qua hai request | `approvalHandler` đang chờ ngay trong một lần gọi | Khi thiết kế endpoint chat |
| Thu hồi quyền: hội thoại cũ vẫn chứa số công nợ đã xem | Cần chính sách của công ty | Trước khi chạy thật |
| Mã chống tạo phiếu trùng gửi kèm sang ERP | ERP đang là bản giả | Khi nối ERP thật |

**Giới hạn còn lại:** nếu máy tắt hẳn đúng lúc ERP vừa tạo phiếu, phần ghi bù không kịp chạy. Chỉ có mã chống trùng ở phía ERP mới xử lý được trọn vẹn.

## 8. Cần bạn chốt

1. Bỏ hẳn `/save` như §5.5? Đề xuất: **bỏ**.
2. Hội thoại cũ giữ bao lâu? Đề xuất: **chưa tự xoá**, chốt khi làm web. Claude Code mặc định giữ 30 ngày.
