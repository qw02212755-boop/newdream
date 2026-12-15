using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public class PlayerClassTests : IDbContextFactory<GameDbContext>, IDisposable
{
    private static readonly ClassCatalog Catalog = ClassDefaults.Read();
    private static readonly EntryConditions Ready = new(true, "入職神官", 3, 2);
    private static CharacterInstance Player(int level = 100, int str = 10, int intelligence = 10) =>
        new GrowthPlan("test", "合成", "地", null, 0, null, level, [.. Enumerable.Repeat(10L, 198)], "Manual",
            5, ["STR", "INT"], [str, intelligence], [1000, 1000], [0, 0]).Spawn(42);
    private static CharacterInstance Preview(CharacterInstance p, EntryConditions? check = null, int job = 0) =>
        PlayerClassChange.Preview(p, Catalog, Catalog.Classes[job].Id, check ?? Ready, Guid.NewGuid());

    [Theory]
    [InlineData(99)]
    [InlineData(200)]
    public void RejectOutsideRange(int level) => Assert.Throws<InvalidOperationException>(() => Preview(Player(level)));

    [Theory]
    [InlineData(100, 1)]
    [InlineData(120, 21)]
    [InlineData(150, 51)]
    [InlineData(180, 81)]
    [InlineData(199, 100)]
    public void SeparateLevels(int level, int display)
    {
        var p = Player(level);
        Assert.Equal(level, p.EffectiveStatLevel);
        var next = Preview(p);
        Assert.Equal(level, next.PreTransitionLevel);
        Assert.Equal(display, next.DisplayLevel);
        Assert.Equal(display + 100, next.EffectiveStatLevel);
        Assert.Equal(1, next.ClassChangeCount);
        foreach (var purpose in new[] { "equipment", "skill", "experience", "quest", "monster", "combat", "stat" })
            Assert.Equal(display, new DisplayLevelPolicy().Resolve(next, purpose));
    }

    [Fact]
    public void Eligibility()
    {
        Assert.Throws<InvalidOperationException>(() => Preview(Player(str: 11), job: 3));
        Assert.Throws<InvalidOperationException>(() => Preview(Player(intelligence: 11)));
        Assert.Equal("warrior", Preview(Player()).Entry!.Class.SeriesId);
        Assert.Equal("mage", Preview(Player(), job: 3).Entry!.Class.SeriesId);
        var final = Catalog with { Rules = Catalog.Rules with { StatSource = "Final" } };
        Assert.Throws<InvalidOperationException>(() => PlayerClassChange.Preview(Player(), final, Catalog.Classes[0].Id,
            Ready with { FinalStrength = 1, FinalIntelligence = 10 }, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(false, 3, "入職神官")]
    [InlineData(true, 2, "入職神官")]
    [InlineData(true, 3, "其他")]
    public void RequiredServices(bool trial, int space, string officer) =>
        Assert.Throws<InvalidOperationException>(() => Preview(Player(), new(trial, officer, space, 2)));

    [Fact]
    public async Task SandboxPreservesPlayerAndGatesSkill()
    {
        var p = Player(99);
        p.Gain(12);
        p.Preview(new Dictionary<string, int> { { "STR", 3 } });
        p.Confirm();
        var json = JsonSerializer.Serialize(p);
        var sandbox = new SandboxEntry(Ready);
        var next = await sandbox.RunAsync(p, Catalog, "class.killer");
        Assert.Equal(json, JsonSerializer.Serialize(p));
        Assert.Equal(p.Id, next.Id);
        Assert.Equal(p.Allocated, next.Allocated);
        Assert.Equal(2, next.Unspent);
        Assert.Equal(12, next.TotalExperience);
        Assert.Equal(0, next.Experience);
        Assert.Equal(0, sandbox.Equipped);
        Assert.Equal(0, sandbox.FreeSlots);
        Assert.True(sandbox.Reward!.Claimed);
        Assert.Null(sandbox.Reward.BonusValue);
        Assert.True(next.EligibleForSkillQuest);
        Assert.Null(next.Entry!.QualifiedSkill(false));
        Assert.Equal("skill.killer", next.Entry.QualifiedSkill(true));
        Assert.Throws<InvalidOperationException>(() => Preview(next));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sandbox.GrantAsync(p.Id, sandbox.Reward));
        next.Gain(10);
        Assert.Equal(7, next.Unspent);
        Assert.Equal(new[] { 5, 5 }, next.History.Select(x => x.Award));
    }

    private sealed class SelfFormula(CharacterInstance player, string code) : IStatFormula
    {
        public string? Binding(string id) => id == "stat." + code.ToLowerInvariant() ? "test" : null;
        public decimal? Evaluate(string id, Func<string, decimal?> read) => player.Level * 100;
        public decimal? Evaluate(string id, Func<string, decimal?> read, Func<string, decimal> bonus) => player.Level * 100 + bonus("stat.str");
    }

    [Theory]
    [InlineData(0, "殺手", "ATK", "暗殺")]
    [InlineData(1, "武士", "DEF", "聖殿之盾")]
    [InlineData(2, "騎士", "SPD", "騎士精神")]
    [InlineData(3, "智者", "MATK", "詛咒")]
    [InlineData(4, "牧師", "MDEF", "安息")]
    [InlineData(5, "先知", "SPD", "預言")]
    public void DynamicBonus(int index, string name, string code, string skill)
    {
        var p = Preview(Player(), job: index);
        var job = p.Entry!.Class;
        Assert.Equal((name, code, skill), (job.Name, job.BonusStatCode, job.SkillName));
        var stats = JsonSerializer.Deserialize<StatDefinition[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "stats.json")), JsonSerializerOptions.Web)!;
        var container = new StatContainer(stats, new SelfFormula(p, code)) { CurrentClass = job };
        container.AddBonus(code, "裝備", BonusLayer.Equipment, 20);
        container.AddBonus("STR", "裝備", BonusLayer.Equipment, 10);
        if (code == "SPD") container.AddBonus(code, "馬鞍", BonusLayer.Equipment, 30);
        Assert.Equal(10, container.Get(code).ClassBonus);
        Assert.Equal(code == "SPD" ? 170 : 140, container.Evaluate(code));
        p.Gain(10);
        Assert.Equal(20, container.Get(code).ClassBonus);
        container.CurrentClass = null;
        Assert.Equal(0, container.Get(code).ClassBonus);
    }

    readonly string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
    public GameDbContext CreateDbContext() => new(new DbContextOptionsBuilder<GameDbContext>().UseSqlite($"Data Source={file};Pooling=False").Options);
    public void Dispose() => File.Delete(file);

    sealed class FakeFactory(bool fail = false) : IEntryServiceFactory
    {
        public IEntryServices Bind(GameDbContext db) => new Fake(db, fail);
    }
    sealed class Fake(GameDbContext db, bool fail) : IEntryServices
    {
        public Task<EntryConditions> InspectAsync(Guid id, EntryRules rules) => Task.FromResult(Ready);
        public Task UnequipAsync(Guid id) => db.Database.ExecuteSqlRawAsync("INSERT INTO TestBag VALUES ('卸裝')");
        public async Task GrantAsync(Guid id, CloakReward cloak)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO TestBag VALUES ({cloak.CloakId})");
            if (fail) throw new IOException("模擬發放失敗");
        }
    }
    async Task<Guid> Setup()
    {
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE TestBag (Item TEXT)");
        var p = Player(99);
        p.Gain(10);
        await new CharacterStore(this).SaveAsync(p, 0);
        return p.Id;
    }
    async Task<int> Count()
    {
        await using var db = CreateDbContext();
        return await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM TestBag").SingleAsync();
    }

    [Fact]
    public async Task MissingServicesAndRollback()
    {
        var id = await Setup();
        var store = new CharacterStore(this, new FakeFactory(true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new CharacterStore(this).EnterAsync(id, 1, 1, Guid.NewGuid(), "class.killer"));
        await Assert.ThrowsAsync<IOException>(() => store.EnterAsync(id, 1, 1, Guid.NewGuid(), "class.killer"));
        Assert.Empty(await store.HistoryAsync());
        Assert.Equal(0, await Count());
        var (p, v) = await store.LoadAsync(id);
        Assert.Null(p.Entry);
        Assert.Equal(1, v);
        Assert.Equal(100, p.Level);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(Preview(p), v));
    }

    [Fact]
    public async Task PersistRulesAndRejectStale()
    {
        var id = await Setup();
        var store = new CharacterStore(this, new FakeFactory());
        await store.UpdateAsync(Catalog with { Rules = Catalog.Rules with { Minimum = 101 } });
        Assert.Equal(101, (await new CharacterStore(this).ReadAsync()).Rules.Minimum);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.UpdateAsync(Catalog));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.EnterAsync(id, 1, 1, Guid.NewGuid(), "class.killer"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.EnterAsync(id, 0, 2, Guid.NewGuid(), "class.killer"));
    }

    [Fact]
    public async Task ConcurrentAndRepeatedCallsAwardOnce()
    {
        var id = await Setup();
        var store = new CharacterStore(this, new FakeFactory());
        var key = Guid.NewGuid();
        var calls = Enumerable.Range(0, 3).Select(_ => Task.Run(() => store.EnterAsync(id, 1, 1, key, "class.killer"))).ToArray();
        var results = await Task.WhenAll(calls);
        Assert.Single(results.Distinct());
        var restart = new CharacterStore(this, new FakeFactory());
        await Assert.ThrowsAsync<InvalidOperationException>(() => restart.EnterAsync(id, 2, 1, Guid.NewGuid(), "class.knight"));
        Assert.Equal(2, await Count());
        var log = Assert.Single(await restart.HistoryAsync());
        Assert.Equal(100, JsonSerializer.Deserialize<CharacterInstance>(log.Before)!.Level);
        Assert.Equal(1, JsonSerializer.Deserialize<CharacterInstance>(log.After)!.Level);
        var (p, v) = await restart.LoadAsync(id);
        Assert.Equal("class.killer", p.Plan.ClassId);
        Assert.Equal(id, p.Id);
        Assert.Single(p.History);
        p.Gain(10);
        Assert.Equal(3, await restart.SaveAsync(p, v));
    }

    private class Content(ContentDefinition[] definitions) : IContentStore
    {
        public Task<ContentDefinition[]> ReadAsync() => Task.FromResult(definitions);
        public Task UpdateAsync(Func<ContentDefinition[], ContentDefinition[]> change) => throw new NotSupportedException();
    }

    [Fact]
    public async Task LiveFormulaTracksLevelAndAllocation()
    {
        var stats = JsonSerializer.Deserialize<StatDefinition[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "stats.json")), JsonSerializerOptions.Web)!;
        var formula = new FormulaDefinition
        {
            Id = "test",
            Name = "試算",
            Code = "test",
            Description = "合成",
            Kind = "formula",
            SourceType = "Custom",
            VerificationStatus = "Approved",
            Category = "測試",
            TargetStatId = "stat.atk",
            Version = 1,
            Enabled = true,
            Expression = "LV + FINAL.STR"
        };
        var actor = Preview(Player());
        var catalog = new ContentCatalog(new Content([.. stats, formula]));
        var live = await catalog.CharacterStatsAsync(actor, 1, 0);
        live.AddBonus("STR", "裝備", BonusLayer.Equipment, 40);
        Assert.Equal(52.1m, live.Evaluate("ATK"));
        actor.Gain(10);
        actor.Preview(new Dictionary<string, int> { { "STR", 5 } });
        actor.Confirm();
        Assert.Equal(58.7m, live.Evaluate("ATK"));
        Assert.Equal(1.7m, live.Get("ATK").ClassBonus);
    }

    [Fact]
    public void PetAndUnknownAbilityExcluded()
    {
        var pet = (Player().Plan with { Friendship = 10 }).Spawn(1);
        Assert.Throws<InvalidOperationException>(() => Preview(pet));
        Assert.Null(Catalog.Classes[0].Bonus("ATK", null));
    }

    [Fact]
    public async Task IndependentRequestsCannotBothCommit()
    {
        var id = await Setup();
        var store = new CharacterStore(this, new FakeFactory());
        async Task<bool> Request()
        {
            try { await store.EnterAsync(id, 1, 1, Guid.NewGuid(), "class.killer"); return true; }
            catch (InvalidOperationException) { return false; }
        }
        var results = await Task.WhenAll(Task.Run(Request), Task.Run(Request));
        Assert.Single(results, x => x);
        Assert.Single(await store.HistoryAsync());
        Assert.Equal(2, await Count());
    }

    [Fact]
    public async Task LegacySnapshotWithoutEntryRetainsHistory()
    {
        var id = await Setup();
        await using var db = CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("UPDATE Characters SET Snapshot=json_remove(Snapshot,'$.Entry')");
        var store = new CharacterStore(this, new FakeFactory());
        var (legacy, version) = await store.LoadAsync(id);
        Assert.Null(legacy.Entry);
        Assert.Single(legacy.History);
        await store.EnterAsync(id, version, 1, Guid.NewGuid(), "class.killer");
        var (current, _) = await store.LoadAsync(id);
        Assert.Equal(legacy.Id, current.Id);
        Assert.Equal(JsonSerializer.Serialize(legacy.History), JsonSerializer.Serialize(current.History));
        Assert.Equal(legacy.Unspent, current.Unspent);
        Assert.Equal(legacy.Plan.Caps.ToArray(), current.Plan.Caps.ToArray());
    }

    [Fact]
    public async Task NewSeriesAndClassSurviveRestart()
    {
        await Setup();
        var custom = Catalog.Classes[0] with { Id = "custom.job", Code = "CUSTOM", SeriesId = "new", Percent = 8 };
        var value = Catalog with
        {
            Classes = [..Catalog.Classes, custom],
            Series = [..Catalog.Series, new("new","自訂","STR")]
        };
        await new CharacterStore(this).UpdateAsync(value);
        var loaded = await new CharacterStore(this).ReadAsync();
        var preview = PlayerClassChange.Preview(Player(), loaded, custom.Id, Ready, Guid.NewGuid());
        Assert.Equal(8, preview.Entry!.Class.Bonus("ATK",100));
        Assert.Equal(6, ClassDefaults.Read().Classes.Length);
    }
}
