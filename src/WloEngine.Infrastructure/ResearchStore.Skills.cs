using Microsoft.Data.Sqlite;
using System.Text.Json;
using WloEngine.Domain;
namespace WloEngine.Infrastructure;

public record CastPreview(SkillOrder? Order, SkillResult Result);
public sealed partial class ResearchStore
{
    private SqliteConnection SkillDb()
    {
        var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS skill_trials(
                scene TEXT NOT NULL, revision INTEGER NOT NULL, request TEXT UNIQUE,
                payload TEXT NOT NULL, PRIMARY KEY(scene,revision))
            """;
        cmd.ExecuteNonQuery();
        return db;
    }
    public Guid[] SceneIds()
    {
        using var db = SkillDb();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT scene FROM skill_trials WHERE revision=0 ORDER BY rowid DESC";
        using var reader = cmd.ExecuteReader();
        var ids = new List<Guid>();
        while (reader.Read()) ids.Add(reader.GetGuid(0));
        return ids.ToArray();
    }
    private static CastPreview? Latest(SqliteConnection db, Guid id, SqliteTransaction? tx = null, int? revision = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT payload FROM skill_trials WHERE scene=$id AND ($v IS NULL OR revision=$v) ORDER BY revision DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$v", (object?)revision ?? DBNull.Value);
        return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<CastPreview>(json) : null;
    }
    public CastPreview Scene(Guid id, int? revision = null)
    {
        using var db = SkillDb();
        return Latest(db, id, null, revision) ?? throw new InvalidDataException("查無試算版本。");
    }
    public CastPreview PreviewSkill(Guid id, int revision, SkillOrder order)
    {
        var scene = Scene(id).Result.Scene;
        if (scene.Revision != revision) throw new InvalidDataException("場景已變更，請重新載入。");
        return new(order, scene.Resolve(order));
    }
    public void StartScene(SkillScene scene)
    {
        if (scene.Revision != 0 || scene.Id == Guid.Empty) throw new InvalidDataException("場景版本錯誤。");
        scene.Skill.Validate();
        using var db = SkillDb();
        using var tx = db.BeginTransaction();
        Insert(db, tx, new(null, new(scene, [])));
        tx.Commit();
    }
    public CastPreview ConfirmSkill(CastPreview preview)
    {
        var proposed = preview.Result.Scene;
        var order = preview.Order ?? throw new InvalidDataException("缺少操作。");
        using var db = SkillDb();
        using var tx = db.BeginTransaction();
        using var find = db.CreateCommand();
        find.Transaction = tx;
        find.CommandText = "SELECT payload FROM skill_trials WHERE request=$key";
        find.Parameters.AddWithValue("$key", order.Request);
        if (find.ExecuteScalar() is string saved)
        {
            if (saved != JsonSerializer.Serialize(preview)) throw new InvalidDataException("請求碼已使用。");
            return JsonSerializer.Deserialize<CastPreview>(saved)!;
        }
        var current = Latest(db, proposed.Id, tx)?.Result.Scene;
        if (current == null || current.Revision != proposed.Revision - 1) throw new InvalidDataException("預覽已過期。");
        var actual = new CastPreview(order, current.Resolve(order));
        if (JsonSerializer.Serialize(actual) != JsonSerializer.Serialize(preview)) throw new InvalidDataException("試算結果不一致。");
        Insert(db, tx, actual);
        tx.Commit();
        return actual;
    }
    private static void Insert(SqliteConnection db, SqliteTransaction tx, CastPreview entry)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO skill_trials VALUES($id,$v,$key,$json)";
        cmd.Parameters.AddWithValue("$id", entry.Result.Scene.Id);
        cmd.Parameters.AddWithValue("$v", entry.Result.Scene.Revision);
        cmd.Parameters.AddWithValue("$key", (object?)entry.Order?.Request ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(entry));
        cmd.ExecuteNonQuery();
    }
}
