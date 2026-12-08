namespace ErpChatbot.Core.Models;

public sealed record StructuredResult<T>(T? Value, string? Error, int Attempts)
{
    public bool IsSuccess => Error is null && Value is not null;
}
