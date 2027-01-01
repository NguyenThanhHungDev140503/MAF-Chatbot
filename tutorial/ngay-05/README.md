# Ngày 5: Tool đọc dữ liệu ERP

- `ErpApi`: ERP giả lập (token mẫu `demo-hung`, `demo-lan`)
- `ErpTools`: thư viện bộ tool, DTO và agent
- `Ex1`: schema và kích thước dữ liệu (không cần mô hình)
- `Ex2`: chat, đổi người dùng bằng `/user demo-lan`
- `Ex3`: câu hỏi mập mờ
- `Ex4`: bộ kiểm 10 câu

```bash
dotnet run --project ErpApi          # cửa sổ 1, cổng 5080
dotnet run --project Ex2 -- demo-hung  # cửa sổ 2
```

Mặc định dùng Ollama với `qwen2.5:7b`. Đổi mô hình bằng `LLM_PROVIDER`, `LLM_MODEL`, `OPENAI_ENDPOINT`, `OPENAI_API_KEY`.
