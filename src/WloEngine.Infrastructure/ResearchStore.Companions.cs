using Microsoft.Data.Sqlite;
using System.Text.Json;
using WloEngine.Domain;

namespace WloEngine.Infrastructure;

public record TrialStep(Guid Request, int Revision, TrialAction? Action, CompanionTrial? Before, CompanionTrial After, DateTimeOffset At, BagAction? Operation = null);
public sealed partial class ResearchStore
{
    private SqliteConnection Trials()
    {
        var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS companion_trials(
              actor TEXT, revision INTEGER, request TEXT UNIQUE, payload TEXT NOT NULL,
              PRIMARY KEY(actor,revision))
            """;
        cmd.ExecuteNonQuery();
        return db;
    }

    public Guid[] TrialIds()
    {
        using var db = Trials();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT actor FROM companion_trials WHERE revision=0 ORDER BY rowid DESC";
        using var reader = cmd.ExecuteReader();
        var ids = new List<Guid>();
        while (reader.Read()) ids.Add(reader.GetGuid(0));
        return ids.ToArray();
    }

    public TrialStep[] Steps(Guid id)
    {
        using var db = Trials();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT payload FROM companion_trials WHERE actor=$id ORDER BY revision DESC";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        var steps = new List<TrialStep>();
        while (reader.Read())
        {
            var step = JsonSerializer.Deserialize<TrialStep>(reader.GetString(0))!;
            if (step.After.Items.Bag is { } bag) step.After.Pet.BindBag(Inventory.FromSnapshot(bag));
            if (step.Before?.Items.Bag is { } prior) step.Before.Pet.BindBag(Inventory.FromSnapshot(prior));
            steps.Add(step);
        }
        return steps.ToArray();
    }

    public void StartTrial(CharacterInstance pet, CompanionRules rules, int stars, bool equipped)
    {
        if (pet is not PetInstance || pet.Plan.TemplateId != rules.TemplateId || stars < 0 || string.IsNullOrWhiteSpace(rules.Version))
            throw new InvalidDataException("模板、星數或版本不符。");
        var state = new CompanionTrial(pet, rules, new(stars, equipped ? ["防具", "武器"] : [], [], []));
        SaveStep(new(Guid.NewGuid(), 0, null, null, state.LinkBag(), DateTimeOffset.UtcNow));
    }

    public TrialStep CheckTrial(Guid id, int revision, TrialAction action, Guid? token = null)
    {
        var current = Steps(id).First();
        if (current.Revision != revision) throw new InvalidDataException("版本已更新，請重新載入。");
        var request = token ?? Guid.NewGuid();
        return new(request, revision + 1, action, current.After, current.After.Apply(action, request), DateTimeOffset.UtcNow);
    }

    public void TrialBag(Guid id, int revision, BagCommand command)
    {
        var current = Steps(id).First();
        if (current.Revision != revision) throw new InvalidDataException("背包版本過期。");
        var next = current.After.MoveItem(command);
        SaveStep(new(command.Request, checked(revision + 1), null, current.After, next, DateTimeOffset.UtcNow, command.Action));
    }

    public void ConfirmTrial(TrialStep preview)
    {
        var step = CheckTrial(preview.After.Pet.Id, preview.Revision - 1, preview.Action!.Value, preview.Request);
        if (JsonSerializer.Serialize(step.Before) != JsonSerializer.Serialize(preview.Before) ||
            JsonSerializer.Serialize(step.After) != JsonSerializer.Serialize(preview.After))
            throw new InvalidDataException("預覽不符。");
        SaveStep(step with { Request = preview.Request });
    }

    // 僅追加完整快照。並行寫入同一下一版時，複合主鍵只允許一筆成功。
    private void SaveStep(TrialStep step)
    {
        using var db = Trials();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO companion_trials VALUES($id,$revision,$request,$payload)";
        cmd.Parameters.AddWithValue("$id", step.After.Pet.Id);
        cmd.Parameters.AddWithValue("$revision", step.Revision);
        cmd.Parameters.AddWithValue("$request", step.Request);
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(step));
        try { cmd.ExecuteNonQuery(); tx.Commit(); }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode is 1555 or 2067)
        { throw new InvalidDataException("操作重複或版本過期。", e); }
    }
}
