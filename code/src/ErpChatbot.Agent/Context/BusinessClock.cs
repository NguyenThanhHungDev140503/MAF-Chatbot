namespace ErpChatbot.Agent.Context;

// "Hôm nay" của doanh nghiệp, tính theo giờ Việt Nam: server chạy UTC vẫn ra đúng ngày.
public sealed class BusinessClock(TimeProvider time)
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime);
}
