using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;
using static WloEngine.Domain.BagAction;

namespace WloEngine.Tests;

public class ItemTests : IDbContextFactory<GameDbContext>, IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    public GameDbContext CreateDbContext() => new(new DbContextOptionsBuilder<GameDbContext>().UseSqlite($"Data Source={dir}/test.db;Pooling=False").Options);
    public ItemTests() { using var db = CreateDbContext(); db.Database.Migrate(); }
    public void Dispose() => Directory.Delete(dir, true);
    static CharacterInstance Actor(string? category = null) => new GrowthPlan("pet.test05", "測試", "地", null, 0,
        category == null ? null : 50, 100, [.. Enumerable.Repeat(1L, 100)], "Manual", 1, ["STR"], [10], [1000], [0], category).Spawn(1);
    static ItemTemplate Potion => ItemTemplate.Custom("p", "測試") with { Stack = 10 };
    static ItemTemplate Gear => ItemTemplate.Custom("g", "測試", "頭") with { Stat = "STR", Bonus = 5 };
    static BagCommand Add(ItemTemplate t, int n = 1) => new(Guid.NewGuid(), 取得, Amount: n, Template: t);
    static BagCommand Op(BagAction action, int from = 0, int to = 1, int n = 1) => new(Guid.NewGuid(), action, from, to, n);
    [Fact]
    public void SplitMergeAndLimits()
    {
        var a = Actor();
        a.BindBag(new(a.Id, 2));
        a.ChangeBag(Add(Potion, 10));
        a.ChangeBag(Op(拆分, n: 4));
        Assert.Equal(6, a.Bag.Rows[0].Quantity);
        a.ChangeBag(Op(移動, 1, 0));
        Assert.Single(a.Bag.Rows);
        a.ChangeBag(Add(Potion, 1));
        Assert.Throws<InvalidDataException>(() => a.ChangeBag(Op(移動)));
        Assert.Throws<InvalidDataException>(() => a.ChangeBag(Op(消耗, n: 11)));
        Assert.Throws<InvalidDataException>(() => a.ChangeBag(Add(Potion, -1)));
        Assert.Throws<InvalidDataException>(() => a.ChangeBag(Add(Potion, int.MaxValue)));
        Assert.Equal(11, a.Bag.Count("p"));
    }
    [Fact]
    public void RejectWrongWearer()
    {
        foreach (var t in new[] { Gear with { Owner = "主角" }, Gear with { Minimum = 101 }, Gear with { Actor = "other" }, Gear with { Form = "乙" }, Gear with { ClassId = "mage" } })
        {
            var p = Actor("HumanPet");
            p.ChangeBag(Add(t));
            Assert.Throws<InvalidDataException>(() => p.ChangeBag(Op(穿戴)));
        }
        var beast = Actor("BeastPet");
        beast.ChangeBag(Add(Gear with { Owner = "人寵" }));
        Assert.Throws<InvalidDataException>(() => beast.ChangeBag(Op(穿戴)));
    }
    [Fact]
    public async Task PinnedVersionAndRestart()
    {
        var catalog = new ContentCatalog(new SqliteContentStore(this));
        await catalog.ImportStatsAsync(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/stats.json")));
        await catalog.SaveItemAsync(Gear, null);
        var a = Actor();
        a.ChangeBag(Add((await catalog.ItemsAsync()).Single()));
        await catalog.SaveItemAsync(Gear with { Bonus = 30 }, 1);
        Assert.Equal(2, (await catalog.ItemsAsync()).Single().Version);
        a.ChangeBag(Op(穿戴));
        var db = new EfGameplayStore(this);
        await db.SaveAsync(a.Bag, 0, Guid.NewGuid());
        a.BindBag((await new EfGameplayStore(this).LoadAsync(a.Id))!);
        var stats = await catalog.CharacterStatsAsync(a, null, null);
        a.Bag.Attach(stats);
        Assert.Equal(15m, stats.Evaluate("STR"));
        Assert.Equal(10, a.Value(0));
        a.ChangeBag(Op(卸下));
        Assert.Equal(10m, stats.Evaluate("STR"));
        Assert.Equal(10m, (await catalog.CharacterStatsAsync(a, null, null)).Evaluate("STR"));
        a.ChangeBag(Op(穿戴));
        Assert.Equal(15m, stats.Evaluate("STR"));
        a.Bag.Unequip("頭");
        Assert.Equal(10m, stats.Evaluate("STR"));
    }
    [Fact]
    public async Task ConcurrentConsumeAndRetry()
    {
        var a = Actor();
        var db = new EfGameplayStore(this);
        a.ChangeBag(Add(Potion, 2));
        await db.SaveAsync(a.Bag, 0, Guid.NewGuid());
        var cmd = Op(消耗, n: 2);
        var next = a.Bag.Apply(cmd, a);
        var other = a.Bag.Apply(Op(消耗, n: 2), a);
        var results = await Task.WhenAll(new[] { next, other }.Select(b => Task.Run(() => Record.ExceptionAsync(() => db.SaveAsync(b, 1, b == next ? cmd.Request : Guid.NewGuid())))));
        Assert.Single(results, x => x == null);
        Assert.IsType<DbUpdateConcurrencyException>(results.Single(x => x != null));
        Assert.Empty((await db.LoadAsync(a.Id))!.Rows);
        Assert.Throws<InvalidDataException>(() => next.Apply(cmd, a));
    }
    [Fact]
    public async Task OriginMapping()
    {
        var c = new ContentCatalog(new SqliteContentStore(this));
        await c.ImportStatsAsync(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/stats.json")));
        var t = Potion with { Origin = new("PC", new string('a', 64), "12") };
        await c.SaveItemAsync(t, null);
        Assert.Contains("來源對照重複", (await Assert.ThrowsAsync<InvalidDataException>(() => c.SaveItemAsync(Gear with { Origin = t.Origin }, null))).Message);
        await c.SaveItemAsync(Gear with { Origin = t.Origin! with { OriginalId = null } }, null);
        Assert.Equal(2, (await c.ItemsAsync()).Length);
    }
    [Fact]
    public void FullTrialBagStopsRebirth()
    {
        var a = Actor("HumanPet");
        var db = new ResearchStore(dir);
        var rules = CompanionRules.Cloud();
        rules.Fields["轉生材料"] = new("p", "測試", "Custom");
        db.StartTrial(a, rules, 2, false);
        db.TrialBag(a.Id, 0, Add(Potion, 400));
        int rev = 1;
        foreach (var action in new[] { TrialAction.完成任務, TrialAction.劇情死亡, TrialAction.劇情復活 })
            db.ConfirmTrial(db.CheckTrial(a.Id, rev++, action));
        Assert.ThrowsAny<InvalidOperationException>(() => db.CheckTrial(a.Id, rev, TrialAction.轉生));
        var last = db.Steps(a.Id)[0];
        Assert.Equal(rev, last.Revision);
        Assert.Equal(400, last.After.Pet.Bag.Count("p"));
        Assert.Empty(last.After.Items.Weapons);
        Assert.Equal(StoryStage.復活, last.After.Story);
        db.TrialBag(a.Id, rev++, Op(消耗, n: 10));
        var reward = db.CheckTrial(a.Id, rev, TrialAction.轉生);
        using var con = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dir}/growth-research.db;Pooling=False");
        con.Open();
        using var sql = con.CreateCommand();
        sql.CommandText = "CREATE TRIGGER abort_reward AFTER INSERT ON companion_trials BEGIN SELECT RAISE(ABORT,'test'); END;";
        sql.ExecuteNonQuery();
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => db.ConfirmTrial(reward));
        Assert.Equal(390, db.Steps(a.Id)[0].After.Pet.Bag.Count("p"));
        Assert.Empty(db.Steps(a.Id)[0].After.Items.Weapons);
        sql.CommandText = "DROP TRIGGER abort_reward";
        sql.ExecuteNonQuery();
        db.ConfirmTrial(reward);
        Assert.Throws<InvalidDataException>(() => db.ConfirmTrial(reward));
        var saved = new ResearchStore(dir).Steps(a.Id)[0].After.Pet.Bag;
        Assert.Equal(389, saved.Count("p"));
        Assert.Single(saved.Rows, x => x.Item.Source == "轉生");
    }
    [Fact]
    public void OldSnapshot()
    {
        var id = Guid.NewGuid();
        var bag = Inventory.FromSnapshot(new(id, 3, 2, [new("p", 2, 5)], new() { ["頭"] = "hat" }));
        Assert.Equal(2, bag.Count("p"));
        Assert.Equal("hat", bag.Equipment["頭"]);
        Assert.Equal(2, bag.Version);
    }
}
