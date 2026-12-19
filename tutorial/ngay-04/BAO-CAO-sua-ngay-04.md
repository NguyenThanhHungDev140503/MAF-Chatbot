# Báo cáo: sửa bài Ngày 4 theo best practice

Ngày 11/12/2026. Chưa commit.

## A. Tóm tắt

Đã sửa 4 bài code mẫu (Ex1–Ex4) và mở hai "ổ cắm" trong dự án thật để thêm tính năng mà không phải sửa class cũ (Open/Closed Principle).

Ví dụ đời thường: trước đây muốn thêm đèn phải đục tường đi dây, giờ chỉ việc cắm vào ổ.

## B. Chi tiết code

### B1. Dự án thật: thêm nguồn ngữ cảnh và nơi lưu lịch sử

File `code/src/ErpChatbot.Agent/Services/AgentPipeline.cs`, dòng 17–18 và 38–45.

```csharp
IEnumerable<AIContextProvider>? contextProviders = null,   // thông tin thêm cho AI
ChatHistoryProvider? historyProvider = null                // nơi lưu lịch sử; bỏ trống = trong bộ nhớ
```

Muốn thêm: viết 1 class rồi đăng ký ở `Program.cs`, ví dụ `builder.Services.AddSingleton<AIContextProvider, MyProvider>();`. Dùng đúng kiểu có sẵn của MAF, không tạo interface mới. Agent cũng có `Id` cố định `erp-assistant`.

### B2. Dự án thật: mỗi lệnh CLI là một class

File mới `code/src/ErpChatbot.Cli/CliCommands.cs`, interface ở dòng 7. `CliRunner.cs` bỏ chuỗi `if` dài, thay bằng tra tên lệnh (dòng 92).

Thêm lệnh `/save` sau này: viết `SaveCommand : ICliCommand`, thêm `builder.Services.AddScoped<ICliCommand, SaveCommand>();`. Dòng trợ giúp `/help` tự cập nhật. Hai lệnh trùng tên thì báo lỗi ngay khi khởi động.

### B3. Ex3: bốn lỗi an toàn

| Lỗi cũ | Cách sửa | Vị trí (`Ex3/`) |
|---|---|---|
| Sửa mã hội thoại thành `../../x` là đọc được file lạ | Chỉ nhận mã dạng GUID | `FileChatHistoryProvider.cs:60` |
| Ai cầm session cũng mở được | File ghi tên chủ, so với người đang đăng nhập | `FileChatHistoryProvider.cs:73` |
| Hai lượt cùng lúc đè nhau | Khoá theo hội thoại, ghi file tạm rồi đổi tên | `FileChatHistoryProvider.cs:41,51` |
| Phân quyền chỉ bằng lời dặn AI | Hàm tra kho chỉ trả hàng của chi nhánh người dùng | `ErpTools.cs:20` |

Lỗi "cắt xong còn 0 tin" cũng hết: dùng chiến lược cắt theo lượt có sẵn (`FileChatHistoryProvider.cs:29`).

Người dùng giờ lấy từ hệ thống đăng nhập (`Func<ErpUser> signedIn`), không lấy từ session đã lưu.

### B4. Ex4: chấm điểm đúng hơn

`Ex4/Grading.cs:12-15` dùng bộ đánh giá có sẵn của MAF:

```csharp
// Đúng tên VÀ đúng tham số
var tools = await agent.EvaluateAsync([ArgumentsAsText(response)], [c.Question],
    new LocalEvaluator(EvalChecks.ToolCallArgsMatch()), expectedToolCalls: [c.ExpectedTools]);
// Bộ có sẵn bỏ qua lời gọi thừa nên đếm thêm
bool toolOk = tools.AllPassed && calls == c.ExpectedTools.Length;
```

Thêm: lượt khởi động không tính giờ, lượt lỗi không làm lệch trung bình, câu không có số liệu không được cộng điểm "Số liệu đúng", mặc định chạy 5 lần, cấu hình sai thì báo rõ.

### B5. Ex1, Ex2

- Mã không tồn tại: chỉ trả lỗi, không trả `quantity = 0` (AI sẽ nói "còn 0 cái").
- Ex2: mất mạng hoặc file hỏng không làm thoát chương trình (`Program.cs:72`); `/save` ghi qua file tạm (dòng 93).
- Ex2: thay bộ đếm tin bằng `CompactionProvider` (dòng 44). Lịch sử lưu giữ đủ, chỉ phần gửi cho AI bị rút gọn.

## C. Kiểm thử

| Kiểm tra | Cách chạy | Kết quả |
|---|---|---|
| Test dự án | `dotnet test code/ErpChatbot.sln` | 192 qua, 2 bỏ qua (cần Ollama), 0 lỗi (trước khi sửa: 186 qua) |
| App dự án với Ollama thật | `/help`, hỏi tồn kho, `/user`, `/whoami`, lệnh sai | Đúng |
| Ex3 an toàn | `dotnet run -- --self-check` | 6/6 đạt |
| Ex4 bộ chấm | `dotnet run -- --self-check` | 6/6 đạt |
| Ex2, Ex3, Ex4 với `llama3.2:3b` | chạy thật | Chạy được. Ex4: tool đúng 8/10, số liệu đúng 8/8 (chạy 2 lần) |
| Ex1 | chỉ build | Build được, chưa chạy |

Test mới: `Agent/AgentPipelineExtensionTests.cs` (provider cắm vào được dùng thật), `Cli/CliCommandExtensionTests.cs` (lệnh mới chạy được, tham số thừa bị từ chối, trùng tên bị chặn).

Một lần test đỏ do chính test mới thiếu lớp kiểm quyền; đã sửa test.

## D. Khó khăn và cách giải quyết

1. **Cách tài liệu khuyên bị lỗi ở MAF 1.29.** Gắn `CompactionProvider` ở tầng chat client (`UseAIContextProviders`) làm mất câu hỏi của người dùng khỏi lịch sử khi có gọi tool, và cũng không cắt đúng. Đã thử riêng bằng mô hình giả:

   | Cách gắn | Gửi cho AI | Lịch sử lưu |
   |---|---|---|
   | Tầng chat client | Mất câu hỏi cũ, không cắt | **Mất mọi câu hỏi** |
   | `ChatClientAgentOptions` | 2 lượt cũ gọn + câu mới | Đủ |

   Nên Ex2 gắn qua `ChatClientAgentOptions`. Khi lên bản MAF mới nên thử lại.
2. **`CompactionProvider` chép tin nhắn vào session** (2437 byte). Ex3 cần session nhỏ nên dùng `AsChatReducer()`; session còn 86 byte.
3. **`ToolCallArgsMatch` không coi số 10 dạng JSON bằng số 10 trong C#.** So tất cả dưới dạng chữ.
4. **Compaction còn nhãn thử nghiệm** (cảnh báo `MAAI001`), API có thể đổi.

## E. Cải thiện

- Bảo mật: kiểm mã hội thoại, kiểm chủ sở hữu, phân quyền trong code.
- Dễ mở rộng: thêm provider hoặc lệnh CLI không sửa class cũ.
- Dễ đọc: `CliRunner.cs` bớt khoảng 80 dòng; Ex3 tách mỗi lớp một file.

## F. Công cụ

C# / .NET 10, Microsoft Agent Framework (dự án 1.28.0, bài học 1.29.0), Microsoft.Extensions.AI, OllamaSharp, Ollama `llama3.2:3b`, xUnit, FluentAssertions, tài liệu Microsoft Learn qua Context7.

## Chưa làm

- `AgentSessionStore` và lưu SQL: dành cho giai đoạn web.
- Chưa bật compaction trong dự án thật: bản thử nghiệm, và chưa cần khi mới chạy console.
- Mỗi mô hình một API key riêng trong Ex4.
- Chưa nâng dự án lên MAF 1.29.

## Đính chính cho file PDF Ngày 4

File PDF không được sửa. Khi đọc, hiểu như sau:

| Trang | PDF viết | Đúng là |
|---|---|---|
| 2 | Bảng điểm các mô hình | Số từ server giả lập, đừng dùng để chọn mô hình |
| 4–5 | Dùng `MessageCountingChatReducer` | Dùng compaction (xem B5 và D1) |
| 5 | Ex3 cắt 10 tin gần nhất, quyền ở instructions | Cắt theo lượt, quyền chặn trong tool (B3) |
| 6, 8 | Đường dẫn `maf-lessons/...`, `maf-research/...` | `tutorial/ngay-04/ngay-04`, `tutorial/roadmap` |
| 7 | Dòng đầu mục "Bài tập tự làm" bị vỡ chữ | "Chạy Ex4 với Ollama thật…" |
