using Microsoft.Data.Sqlite;
namespace QueenBee.Storage;

public sealed partial class Store
{
    // Never run migrations or automatic recovery while examining an original or backup.
    public static object InspectReadOnly(string file)
    {
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(file),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        source.Open();
        object? Read(string sql)
        {
            using var cmd = source.CreateCommand(); cmd.CommandText = sql;
            return cmd.ExecuteScalar();
        }
        Read("PRAGMA query_only=ON");
        Read("PRAGMA trusted_schema=OFF");
        if (!Equals(Read("PRAGMA quick_check"), "ok") || Read("PRAGMA foreign_key_check") != null)
            throw new InvalidDataException("DATABASE_CHECK_FAILED");
        return new
        {
            readOnly = true,
            integrity = "ok",
            version = Read("PRAGMA user_version"),
            devices = Read("SELECT count(*) FROM device"),
            runs = Read("SELECT count(*) FROM run"),
            uncertain = Read("SELECT count(*) FROM action WHERE stage IN ('DISPATCHING','UI_COMPLETED','UNKNOWN')")
        };
    }
}
