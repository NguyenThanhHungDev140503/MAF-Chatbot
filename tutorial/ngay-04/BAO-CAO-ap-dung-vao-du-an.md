# Báo cáo: đưa Ngày 4 vào dự án thật

Ngày 11/12/2026. Chưa commit. Phần sửa code mẫu: xem [BAO-CAO-sua-ngay-04.md](BAO-CAO-sua-ngay-04.md).

## A. Tóm tắt

Trợ lý ERP trong `code/` giờ lưu được hội thoại, tắt đi mở lại vẫn nhớ, xem được lịch sử, tự giới hạn phần gửi cho AI và biết ai đang hỏi.

Lệnh mới: `/save [tên]`, `/load [tên]`, `/history`, `/new`.

## B. Chi tiết code

Thiết kế theo "module sâu": bên ngoài ít thứ phải biết, bên trong tự lo phần khó. Giống tủ gửi đồ: bạn chỉ đưa thẻ và số ngăn, khoá là việc của tủ.

### B1. Kho hội thoại (2 hàm)

`Core/Interfaces/IConversationStore.cs`:

```csharp
Task SaveAsync(string owner, string name, string content, ...);
Task<string?> LoadAsync(string owner, string name, ...);   // null = người này không có
```

`Infrastructure/Services/FileConversationStore.cs` tự lo:
- Chặn tên kiểu `../x` hoặc `/etc/...`.
- Mỗi người một thư mục, nên không đọc được của nhau.
- Ghi file tạm rồi đổi tên, tắt máy giữa chừng không hỏng bản cũ.

### B2. Agent thêm 3 hàm

`IErpAgentService`: `SaveConversationAsync`, `LoadConversationAsync`, `GetHistory`. Chủ hội thoại luôn lấy từ `IUserContext`, người gọi không truyền vào được. `GetHistory` không bao giờ trả kết quả thô của công cụ.

### B3. Giới hạn lịch sử

`Agent/Context/HistoryWindow.cs`, bật trong `AgentPipeline.DefaultHistory()`:

```csharp
ProvideOutputMessageFilter = history => HistoryWindow.LastTurns(history, maxTurns)
```

Chỉ lọc lúc gửi cho AI, bản lưu vẫn đủ. Cắt theo lượt nên không tách "xin duyệt" khỏi "trả lời duyệt". Cấu hình: `Erp:MaxHistoryTurns` (mặc định 20, 0 = không giới hạn).

### B4. AI biết ai đang hỏi

`Agent/Context/ErpUserContextProvider.cs` đưa họ tên, vai trò, ngày hôm nay cho AI ở mỗi lượt. Quyền vẫn do `PermissionGuard` chặn, không dựa vào lời dặn.

### B5. Lệnh CLI

`Cli/ConversationCommands.cs`, đăng ký trong `Program.cs`. Không phải sửa `CliCommandHandler`: đúng nguyên tắc "thêm mới, không sửa cũ" đã mở từ lượt trước. `/new` là tên khác của `/reset`.

## C. Kiểm thử

| Kiểm tra | Kết quả |
|---|---|
| `dotnet test code/ErpChatbot.sln` | 212 qua, 2 bỏ qua (cần Ollama), 0 lỗi |
| Chạy thật: hỏi, đặt mua có duyệt, `/save`, thoát, mở lại, `/load`, `/history` | Đủ lịch sử |
| Chạy thật: đổi sang kế toán rồi `/load` hội thoại của sales | "Không có hội thoại" |

Test mới: `Agent/ConversationTests.cs`, `Infrastructure/FileConversationStoreTests.cs`, `Cli/ConversationCommandTests.cs`.

Bốn fake trong test cũ được thêm 3 hàm mới (ném `NotSupportedException`). Không sửa điều kiện kiểm tra nào.

## D. Khó khăn

1. **`CompactionProvider` làm hỏng luồng duyệt.** Test cũ `TC21` đỏ: lượt phải duyệt hai lần thì mất câu trả lời duyệt đầu, framework ném lỗi. Bỏ nó, dùng `ProvideOutputMessageFilter` (tuỳ chọn ổn định của `InMemoryChatHistoryProvider`). Thêm test hồi quy `SmallHistoryWindow_StillHandlesTwoApprovalsInOneTurn`.
   Ex2 trong bài học vẫn dùng `CompactionProvider` và chạy được vì không có bước duyệt.
2. **Mô hình nhỏ yếu.** Sau khi `/load`, hỏi "Tôi vừa đặt mua mã nào?", `llama3.2:3b` gọi nhầm công cụ tra đơn hàng. `GroundingGuard` chặn đúng. Lịch sử đã được nạp (xem bằng `/history`).

## E. Cải thiện

- Bảo mật: chặn tên file độc hại, cô lập theo người dùng, giấu kết quả thô.
- Chi phí: hội thoại dài không gửi hết cho AI.
- Dữ liệu: thư mục `conversations/` đã thêm vào `.gitignore`.

## F. Công cụ

C# / .NET 10, Microsoft Agent Framework 1.28.0, xUnit, FluentAssertions, Ollama `llama3.2:3b`.

## Giới hạn

- File lưu không mã hoá, chỉ hợp cho một máy. Lên web thì viết `IConversationStore` bằng SQL.
- Người đọc được ổ đĩa thì đọc được mọi hội thoại.
