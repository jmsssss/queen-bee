using System.Text;
using System.Text.Json;

namespace QueenBee.Agent;

// Diagnostic metadata only. Authoritative device evidence is held by the Store.
public sealed class CommandJournal(string directory, int maxBytes = 1024 * 1024, TimeProvider? clock = null)
{
    readonly Lock gate = new();
    string? day;
    int part;
    public void Record(string? verb, int code, long elapsedMs)
    {
        var operation = verb switch
        {
            "batch" or "bindings" or "group" or "template" or "override" or "ping" or "doctor" or "devices" or "script" or "bind" or "session" or "recover" or "run" or
            "queue" or "dequeue" or "stop" or "pause" or "resume" or "halt" or "reset" or "review" or
            "report" or "desktop-exit" => verb,
            _ => "invalid"
        };
        lock (gate)
        {
            try
            {
                var utc = (clock ?? TimeProvider.System).GetUtcNow();
                var stamp = utc.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
                var line = JsonSerializer.Serialize(new { utc, operation, code, elapsedMs }) + "\n";
                Directory.CreateDirectory(directory);
                if (day != stamp)
                {
                    day = stamp;
                    part = 0;
                }
                while (true)
                {
                    var file = new FileInfo(Path.Combine(directory, $"agent-{day}-{part:D4}.jsonl"));
                    if (file.Exists && file.Length > 0 && file.Length + Encoding.UTF8.GetByteCount(line) > maxBytes) { part++; continue; }
                    File.AppendAllText(file.FullName, line);
                    break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("JOURNAL_WRITE_FAILED");
            }
        }
    }
}
