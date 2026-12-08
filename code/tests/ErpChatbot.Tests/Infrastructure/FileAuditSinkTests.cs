using System.Text.Json;
using ErpChatbot.Core.Models;
using ErpChatbot.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ErpChatbot.Tests.Infrastructure;

public class FileAuditSinkTests
{
    [Fact]
    public void ConcurrentRecords_WriteOneValidJsonLineEach()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "audit.jsonl");
        try
        {
            var sink = new FileAuditSink(Options.Create(new AuditOptions { FilePath = path }));
            var prompts = Enumerable.Range(0, 20).Select(i => $"câu \"hỏi\" số {i}\ndòng hai").ToArray();

            Parallel.For(0, prompts.Length, i =>
                sink.Record(new AuditEntry(DateTimeOffset.UtcNow, "sales_user", "run", i, true, prompts[i])));

            var lines = File.ReadAllLines(path);
            lines.Should().HaveCount(20);
            var readBack = new List<string>();
            foreach (var line in lines)
            {
                using var doc = JsonDocument.Parse(line);
                readBack.Add(doc.RootElement.GetProperty("prompt").GetString()!);
            }
            readBack.Should().BeEquivalentTo(prompts);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Record_WhenAnotherWriterHoldsTheFileOpen_StillAppends()
    {
        // Giả lập process thứ hai (cửa sổ CLI khác) đang mở file để ghi.
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "audit.jsonl");
        Directory.CreateDirectory(dir);
        try
        {
            using var otherWriter = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            var sink = new FileAuditSink(Options.Create(new AuditOptions { FilePath = path }));

            sink.Record(new AuditEntry(DateTimeOffset.UtcNow, "sales_user", "run", 1, true, null));
            otherWriter.Dispose();

            File.ReadAllLines(path).Should().ContainSingle();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
