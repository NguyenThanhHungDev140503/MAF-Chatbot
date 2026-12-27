# Báo cáo: tự động lưu hội thoại (2026-12-27)

## A. Tóm tắt
Người dùng chỉ việc chat; hội thoại tự lưu sau mỗi vòng model trả lời xong. `/load` in danh sách, `/load <số>` mở lại. Bỏ `/save`. Sửa lỗi: vòng duyệt bị ngắt khiến model tưởng phiếu bị từ chối. 

## B. Chi tiết
| File | Việc |
|---|---|
| `code/src/ErpChatbot.Agent/Services/Conversation.cs` (mới) | Giữ chủ, id, tiêu đề (câu hỏi đầu, 60 ký tự), ghi bù, lưu, lịch sử |
| `code/src/ErpChatbot.Agent/Services/ErpAgentService.cs` | Chỉ lo một lượt chat; gọi lưu sau mỗi vòng và sau khi ghi bù |
| `code/src/ErpChatbot.Infrastructure/Services/FileConversationStore.cs` | Thêm danh sách; thư mục quyền 0700; bỏ qua file hỏng |
| `IConversationStore`, `IErpAgentService`, `AgentEvents` (Core) | Hợp đồng mới, thêm `ConversationNotSavedEvent` |
| `GetPurchaseRequestTool.cs` (mới), `IErpDataService`, `InMemoryErpDataService`, quyền `PurchaseRequest:Read` | Tra phiếu đề xuất mua (Sales, Admin) |
| `ConversationCommands.cs`, `CliCommands.cs`, `CliRunner.cs`, `Program.cs` | `/load` theo số, cảnh báo khi không lưu được |

Quyết định chính:
```csharp
// Lưu không dùng token hủy của lượt: bấm Ctrl+C không được làm mất bản lưu.
await conversation.SaveAsync(_conversations, CancellationToken.None);
```
Chủ được chốt lúc tạo hội thoại; đổi người mà chưa reset thì lượt chat bị từ chối.

## C. Kiểm thử
- Tự động: `dotnet test code/ErpChatbot.sln`: 227 đạt, 2 bỏ qua (cần `ERP_LIVE=1`). Test mới trong `ConversationTests`, `InterruptedApprovalTests`, `FileConversationStoreTests`, `ConversationCommandTests`.
- Test cũ dùng `/save` được viết lại theo mặt tiền mới của thiết kế, không nới điều kiện.
- Chạy thật với Ollama `llama3.2:3b`:
  - Chat, tạo phiếu, thoát không lưu tay; mở chương trình mới, `/load 1` thấy đủ lịch sử. Đạt.
  - Đổi sang `accountant_user`: `/load` không thấy hội thoại của sales. Đạt.
  - Ctrl+C sau khi tạo phiếu: file lưu có đúng mã `PR-6013`. Đạt.
  - Hỏi lại "phiếu tạo chưa?": **model trả lời sai** (xem D).

  - Rớt mạng thật (cắt proxy sau khi tạo phiếu): file lưu giữ đúng mã `PR-1824`, không có "rejected". Đạt.
  - Không ghi được thư mục lưu: vẫn trả lời, hiện cảnh báo. Đạt.
- Test live (`ERP_LIVE=1`): chọn đúng tool 30/30, báo cáo tồn kho 5/5 mỗi chế độ. Hai test này chỉ ghi số đo, không tự chấm ngưỡng.
- Chưa thử thật: Ctrl+C đúng lúc tool đang chạy (tool giả chạy tức thì).
- Quan sát thêm: hỏi "bạn làm được gì?", model thử gọi tool (bị chặn) rồi trả lời lẫn chữ kỹ thuật.

## D. Khó khăn và vấn đề còn lại
- Model từng dùng nhầm tool tra đơn hàng cho mã `PR-` rồi bịa mã mới. **Đã sửa** bằng tool `get_purchase_request`: hỏi lại phiếu trên model thật đúng 4/4; chọn tool 22/22.
- ERP giả chỉ giữ phiếu trong bộ nhớ: tắt chương trình rồi tra lại mã cũ sẽ ra "Không tìm thấy".
- `dotnet test` đôi khi sập "Internal CLR error", cả trên code cũ. Chưa rõ nguyên nhân.

## E. Cải thiện
Tách `Conversation` khỏi service; thư mục hội thoại chỉ chủ máy đọc được.

Giới hạn: file không mã hóa; thư mục `conversations` tính theo nơi chạy lệnh; hai cửa sổ cùng một hội thoại thì ai lưu sau thắng; chưa tự xóa bản cũ.

## F. Công cụ
C# / .NET 10, Microsoft Agent Framework 1.28.0, Ollama, xUnit, FluentAssertions. Không triển khai, không thêm monitoring.
