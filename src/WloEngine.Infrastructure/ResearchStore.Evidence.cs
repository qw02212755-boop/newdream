using System.Security.Cryptography;
using System.Text.Json;
using WloEngine.Application;

namespace WloEngine.Infrastructure;

public record EvidenceIndex(string Key, PcSource Source, string Sha256, int Size);

public sealed partial class ResearchStore
{
    private Microsoft.Data.Sqlite.SqliteConnection EvidenceDb()
    {
        var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS PcBytes (Hash TEXT PRIMARY KEY, Raw BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS PcReports (
                Id TEXT PRIMARY KEY, Source TEXT NOT NULL, Hash TEXT REFERENCES PcBytes(Hash),
                Size INTEGER NOT NULL, Report TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
        return db;
    }

    public EvidenceReport InspectFile(string path, PcSource source, PcLayout? layout = null, int header = 0, int? width = null, string encoding = "UTF-8")
    {
        if (Path.GetFileName(path) != source.FileName) throw new InvalidDataException("來源檔名不符。");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > PcEvidence.MaxSize) throw new InvalidDataException("檔案超過 32 MiB。");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var report = PcEvidence.Parse(source, bytes, layout, header, width, encoding);
        stream.Position = 0;
        if (Convert.ToHexStringLower(SHA256.HashData(stream)) != report.Sha256)
            throw new InvalidDataException("來源已變動，不保存。");
        Persist(report, bytes);
        return report;
    }

    public EvidenceReport InspectUpload(byte[] bytes, PcSource source, PcLayout? layout, int header, int? width, string encoding)
    {
        var report = PcEvidence.Parse(source, bytes, layout, header, width, encoding);
        Persist(report, bytes);
        return report;
    }

    private void Persist(EvidenceReport report, byte[] bytes)
    {
        using var db = EvidenceDb();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO PcBytes VALUES ($hash,$raw) ON CONFLICT(Hash) DO NOTHING;
            INSERT INTO PcReports VALUES ($id,$source,$hash,$size,$report) ON CONFLICT(Id) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("$hash", report.Sha256);
        cmd.Parameters.AddWithValue("$raw", bytes);
        cmd.Parameters.AddWithValue("$id", report.Key);
        cmd.Parameters.AddWithValue("$source", JsonSerializer.Serialize(report.Source));
        cmd.Parameters.AddWithValue("$size", bytes.Length);
        cmd.Parameters.AddWithValue("$report", JsonSerializer.Serialize(report));
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public EvidenceIndex[] EvidenceSources()
    {
        using var db = EvidenceDb();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Id,Source,Hash,Size FROM PcReports ORDER BY rowid DESC";
        using var reader = cmd.ExecuteReader();
        var list = new List<EvidenceIndex>();
        while (reader.Read()) list.Add(new(reader.GetString(0), JsonSerializer.Deserialize<PcSource>(reader.GetString(1))!,
            reader.GetString(2), reader.GetInt32(3)));
        return list.ToArray();
    }

    public (EvidenceReport Report, byte[] Bytes) Evidence(string key)
    {
        using var db = EvidenceDb();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Report,Raw FROM PcReports JOIN PcBytes USING(Hash) WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", key);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new InvalidDataException("找不到來源。");
        var report = JsonSerializer.Deserialize<EvidenceReport>(reader.GetString(0))!;
        var bytes = (byte[])reader[1];
        if (report.Key != key || report.Sha256 != PcEvidence.Hash(bytes)) throw new InvalidDataException("研究來源不一致。");
        PcEvidence.ValidateProvenance(report.Source, report.Sha256);
        return (report, bytes);
    }
}
