---
name: rbac-tool-checklist
description: Checklist khi thêm hoặc sửa tool ERP, RBAC, HITL approval trong ErpChatbot.Agent
user-invocable: false
---
Áp dụng khi đụng `ErpTools`, `RbacFunctionInvoker`, `ErpAgentService`:

- RBAC kiểm tra TRƯỚC khi yêu cầu duyệt (HITL).
- Fail-closed: thiếu quyền, thiếu context, lỗi bất ngờ thì từ chối.
- Validate đầu vào (quantity > 0, id hợp lệ) trước auto-duyệt ngưỡng.
- Không lộ `ex.Message`/stack ra event hay CLI; chi tiết lỗi chỉ vào log server, event dùng hằng số.
- Tool ghi dữ liệu: cân nhắc idempotency, giới hạn số lượt approval.
- Session phải cô lập theo user; lệnh đổi user cần authn.
- Mỗi hành vi mới có test: quyền đúng, quyền sai, lỗi, đầu vào xấu.
Chi tiết D1–D9: `docs/superpowers/specs/2026-10-28-day-02-function-calling-design.md`.
