using ErpChatbot.Core.Models;

namespace ErpChatbot.Agent.Tools;

// Model chỉ chọn tên kỳ; code tính ngày, vì model nhỏ hay tính sai "tháng trước".
public enum Period { All, Today, ThisMonth, LastMonth, ThisYear }

public static class PeriodRange
{
    public static DateRange Of(Period period, DateOnly today)
    {
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        return period switch
        {
            Period.Today => new(today, today),
            Period.ThisMonth => new(firstOfMonth, today),
            Period.LastMonth => new(firstOfMonth.AddMonths(-1), firstOfMonth.AddDays(-1)),
            Period.ThisYear => new(new DateOnly(today.Year, 1, 1), today),
            _ => default,
        };
    }
}
