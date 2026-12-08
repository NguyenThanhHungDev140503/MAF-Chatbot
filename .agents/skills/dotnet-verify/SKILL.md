---
name: dotnet-verify
description: Build + test ErpChatbot, báo PASS/FAIL ngắn gọn
disable-model-invocation: true
---
Chạy lần lượt:

1. `dotnet build code/ErpChatbot.sln`
2. `dotnet test code/ErpChatbot.sln --no-build`

Báo: build OK/lỗi, số test pass/fail/skip, dòng lỗi quyết định (không dump log).
Test fail: xác định test sai (sửa test) hay logic sai (dừng, báo user).
