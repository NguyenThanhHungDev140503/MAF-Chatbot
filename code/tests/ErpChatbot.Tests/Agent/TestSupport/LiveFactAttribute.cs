namespace ErpChatbot.Tests.Agent.TestSupport;

// Test gọi Ollama thật: mặc định bị bỏ qua, chỉ chạy khi đặt biến môi trường ERP_LIVE=1.
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ERP_LIVE") != "1")
        {
            Skip = "Đặt ERP_LIVE=1 để chạy với Ollama thật";
        }
    }
}
