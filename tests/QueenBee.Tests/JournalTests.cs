using System.Text.Json;
using QueenBee.Agent;
using Xunit;
namespace QueenBee.Tests;

public partial class Suite
{
    sealed class JournalTime : TimeProvider
    {
        public DateTimeOffset Time = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Time;
    }
    [Fact]
    public void JournalRotatesAndRejectsRawOperations()
    {
        var clock = new JournalTime();
        var journal = new CommandJournal(tmp, 140, clock);
        journal.Record("run", 0, 12);
        journal.Record("PRIVATE_USER_DATA", 2, 2);
        clock.Time = clock.Time.AddDays(1);
        journal.Record("halt", 0, 5);
        var files = Directory.GetFiles(tmp, "*.jsonl");
        Assert.Equal(3, files.Length);
        Assert.Single(files, p => p.Contains("19700102", StringComparison.Ordinal));
        foreach (var file in files)
        {
            var content = File.ReadAllText(file);
            Assert.DoesNotContain("PRIVATE_USER_DATA", content);
            using var json = JsonDocument.Parse(content);
            Assert.Equal(4, json.RootElement.EnumerateObject().Count());
        }
    }
}
