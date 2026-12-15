using Microsoft.Data.Sqlite;
using System.Text.Json;
using WloEngine.Application;

namespace WloEngine.Infrastructure;

public sealed partial class ResearchStore(string directory)
{
    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "growth-research.db"),
            Pooling = false
        }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS observations(id TEXT PRIMARY KEY, kind TEXT, payload TEXT)";
        cmd.ExecuteNonQuery();
        return db;
    }

    public Observation[] Read()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT kind,payload FROM observations ORDER BY rowid";
        using var reader = cmd.ExecuteReader();
        var rows = new List<Observation>();
        while (reader.Read()) rows.Add(new(reader.GetString(0), JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(1))!));
        return rows.ToArray();
    }

    public void Insert(IEnumerable<Observation> rows)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        foreach (var row in rows)
        {
            ObservationFile.Validate(row);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO observations VALUES ($id,$kind,$fields)";
            cmd.Parameters.AddWithValue("$id", row.Key);
            cmd.Parameters.AddWithValue("$kind", row.Kind);
            cmd.Parameters.AddWithValue("$fields", JsonSerializer.Serialize(row.Fields));
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException($"第 {row.Line} 行／筆 重複樣本");
        }
        tx.Commit();
    }
}
