using Microsoft.Data.Sqlite;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;
using static WloEngine.Domain.TrialAction;

namespace WloEngine.Tests;

public sealed class CompanionTests : IDisposable
{
    private readonly string path = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(path, true);

    static CompanionTrial Trial(int level = 100, int initial = 10)
    {
        var plan = new GrowthPlan("pet.test05", "雲棠", "地", null, 0, 50, 1,
            [.. Enumerable.Repeat(10L, 100)], "Manual", 1, ["STR"], [initial], [1000], [0]);
        var pet = plan.Spawn(42);
        pet.Gain((level - 1) * 10);
        return new(pet, CompanionRules.Cloud(), new(2, [], [], []));
    }
    static CompanionTrial Dead(CompanionTrial t) => t.Apply(完成任務).Apply(劇情死亡);

    [Fact]
    public void BattleCannotReplaceQuest()
    {
        var t = Trial().Apply(戰鬥死亡);
        Assert.Throws<InvalidDataException>(() => t.Apply(劇情復活));
        Assert.Throws<InvalidDataException>(() => t.Apply(轉生));
        Assert.Throws<InvalidDataException>(() => t.Apply(戰鬥救起).Apply(劇情死亡));
    }

    [Theory]
    [InlineData("復活星數", "Unknown")]
    [InlineData("額外點數", "Conflict")]
    [InlineData("卸裝", "Unknown")]
    [InlineData("次數", "Unknown")]
    public void UnknownBlocks(string key, string status)
    {
        var t = Trial();
        t.Rules.Fields[key] = new("0", "測試", status);
        Assert.Throws<InvalidDataException>(() => Dead(t).Apply(劇情復活).Apply(轉生));
    }

    [Fact]
    public void MissingStar()
    {
        var t = Trial();
        Assert.Throws<InvalidDataException>(() => Dead(t with { Items = t.Items with { Stars = 1 } }).Apply(劇情復活));
    }

    [Fact]
    public void ArmorBlocks()
    {
        var t = Dead(Trial()).Apply(劇情復活);
        Assert.Throws<InvalidDataException>(() => (t with { Items = t.Items with { Equipment = ["防具"] } }).Apply(轉生));
    }

    [Theory]
    [InlineData(99, 10)]
    [InlineData(100, 997)]
    public void GateOrCap(int level, int initial)
    {
        var t = Dead(Trial(level, initial)).Apply(劇情復活);
        Assert.Throws<InvalidDataException>(() => t.Apply(轉生));
        Assert.Empty(t.Items.Weapons);
        Assert.Equal(level, t.Pet.Level);
    }

    (ResearchStore store, Guid id) Setup()
    {
        var t = Trial(100, 996);
        var db = new ResearchStore(path);
        db.StartTrial(t.Pet, t.Rules, 2, false);
        t.Rules.Fields.Clear();
        db.ConfirmTrial(db.CheckTrial(t.Pet.Id, 0, 完成任務));
        db.ConfirmTrial(db.CheckTrial(t.Pet.Id, 1, 劇情死亡));
        return (db, t.Pet.Id);
    }

    [Fact]
    public async Task ConcurrentReviveAndStaleReward()
    {
        var (db, id) = Setup();
        var a = db.CheckTrial(id, 2, 劇情復活);
        var b = db.CheckTrial(id, 2, 劇情復活);
        Assert.Equal(2, db.Steps(id)[0].After.Items.Stars);
        var results = await Task.WhenAll(new[] { a, b }.Select(x => Task.Run(() => Record.Exception(() => db.ConfirmTrial(x)))));
        Assert.Single(results, x => x == null);
        Assert.IsType<InvalidDataException>(results.Single(x => x != null));
        Assert.Throws<InvalidDataException>(() => db.ConfirmTrial(a));
        var next = db.CheckTrial(id, 3, 轉生);
        db.ConfirmTrial(next);
        Assert.Throws<InvalidDataException>(() => db.ConfirmTrial(next));
        var steps = new ResearchStore(path).Steps(id);
        Assert.Equal(5, steps.Length);
        var t = steps[0].After;
        Assert.Equal(id, t.Pet.Id);
        Assert.Equal(0, t.Items.Stars);
        Assert.Single(t.Items.Weapons);
        Assert.Single(t.Items.Skills);
        Assert.Throws<InvalidDataException>(() => t.Apply(完成任務));
        Assert.Equal(4, t.Extra);
        Assert.Equal(1000, t.Pet.Value(0));
        Assert.Equal(99, t.Pet.History.Sum(l => l.Award));
        Assert.Equal(99, t.Pet.Unspent);
        Assert.Equal(1, t.Pet.Level);
        Assert.Equal(100, steps[0].Before!.Pet.Level);
        Assert.Equal(0, steps[0].Before!.Pet.Plan.Rebirth);
    }

    [Fact]
    public void ChangedPreviewRejected()
    {
        var (db, id) = Setup();
        var preview = db.CheckTrial(id, 2, 劇情復活);
        Assert.Throws<InvalidDataException>(() => db.ConfirmTrial(preview with { Before = null }));
        var altered = preview with { After = preview.After with { Items = preview.Before!.Items } };
        Assert.Throws<InvalidDataException>(() => db.ConfirmTrial(altered));
        Assert.Equal(2, db.Steps(id)[0].Revision);
    }

    [Fact]
    public void DatabaseAbortAfterInsert()
    {
        var (db, id) = Setup();
        var preview = db.CheckTrial(id, 2, 劇情復活);
        using var con = new SqliteConnection($"Data Source={path}/growth-research.db;Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "CREATE TRIGGER fail AFTER INSERT ON companion_trials BEGIN SELECT RAISE(ABORT,'test'); END;";
        cmd.ExecuteNonQuery();
        Assert.Throws<SqliteException>(() => db.ConfirmTrial(preview));
        var saved = db.Steps(id)[0];
        Assert.Equal(2, saved.Revision);
        Assert.Equal(StoryStage.死亡, saved.After.Story);
        Assert.Equal(2, saved.After.Items.Stars);
    }

    [Fact]
    public void RewardAbortAndRestart()
    {
        var (db, id) = Setup();
        db.ConfirmTrial(db.CheckTrial(id, 2, 劇情復活));
        var reward = db.CheckTrial(id, 3, 轉生);
        using var con = new SqliteConnection($"Data Source={path}/growth-research.db;Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "CREATE TRIGGER fail AFTER INSERT ON companion_trials BEGIN SELECT RAISE(ABORT,'test'); END;";
        cmd.ExecuteNonQuery();
        Assert.Throws<SqliteException>(() => db.ConfirmTrial(reward));
        Assert.Empty(db.Steps(id)[0].After.Items.Weapons);
        Assert.Equal(3, db.Steps(id)[0].Revision);
        cmd.CommandText = "DROP TRIGGER fail";
        cmd.ExecuteNonQuery();
        db.ConfirmTrial(reward);
        var reopened = new ResearchStore(path);
        Assert.Throws<InvalidDataException>(() => reopened.ConfirmTrial(reward));
        Assert.Single(reopened.Steps(id)[0].After.Items.Weapons);
    }
}
