using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public sealed class GrowthTests : IDbContextFactory<GameDbContext>, IDisposable
{
    private static string FileText(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json"));

    private static T Fixture<T>(string name) =>
        JsonSerializer.Deserialize<T>(FileText(name), JsonSerializerOptions.Web)!;

    private static readonly GrowthDefaults Defaults = Fixture<GrowthDefaults>("growth");
    private static readonly StatDefinition[] Stats = Fixture<StatDefinition[]>("stats");
    private static readonly ContentDefinition[] Rows = Fixture<ContentDefinition[]>("growth-seeds");
    private static readonly CharacterTemplate Hero = Rows.OfType<CharacterTemplate>().First(x => x.Kind == "character");
    private static readonly PetTemplate Pet = Rows.OfType<PetTemplate>().First();
    private static readonly GrowthProfile Power = Rows.OfType<GrowthProfile>().Single(x => x.Id == Pet.GrowthProfileId);
    private static readonly LevelCurve Curve = Rows.OfType<LevelCurve>().First(x => x.Id == Hero.LevelCurveId);
    private static readonly GrowthProfile Manual = Rows.OfType<GrowthProfile>().Single(x => x.Id == Hero.GrowthProfileId);

    private static GrowthPlan Plan(CharacterTemplate? t = null, GrowthProfile? g = null,
        StatDefinition[]? stats = null) => GrowthPlan.Create(t ?? Hero, g ?? (t is PetTemplate ? Power : Manual),
            Curve, stats ?? Stats, Defaults);

    private readonly string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    public GameDbContext CreateDbContext() => new(new DbContextOptionsBuilder<GameDbContext>()
        .UseSqlite($"Data Source={path};Pooling=False").Options);
    public void Dispose() => File.Delete(path);

    private async Task<ContentCatalog> Open()
    {
        using var db = CreateDbContext();
        await db.Database.MigrateAsync();
        var catalog = new ContentCatalog(new SqliteContentStore(this));
        await catalog.ImportAsync(FileText("elements"), "element", true);
        await catalog.ImportStatsAsync(FileText("stats"), true);
        await catalog.ImportGrowthAsync(FileText("growth-seeds"), seed: true);
        return catalog;
    }

    [Theory]
    [InlineData(false, 495)]
    [InlineData(true, 99)]
    public void LevelOneToHundred(bool pet, int award)
    {
        var actor = Plan(pet ? Pet : Hero).Spawn(42);
        actor.Gain(long.MaxValue);
        Assert.Equal(100, actor.Level);
        Assert.Equal(award, actor.Spent + actor.Unspent);
        Assert.Equal(award, actor.History.Sum(x => x.Award));
        Assert.Equal(99, actor.History.Count);
        Assert.Equal(495000, actor.TotalExperience);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("職業甲")]
    public void ClassDoesNotGrantOrChangePoints(string? job)
    {
        var actor = Plan(Hero with { InitialLevel = 10, ClassId = job }).Spawn(0);
        Assert.Empty(actor.History);
        Assert.Equal(0, actor.Unspent);
        actor.Gain(1000);
        Assert.Equal(5, actor.Unspent);
    }

    [Fact]
    public void InsufficientAndMultiLevel()
    {
        var actor = Plan().Spawn(0);
        actor.Gain(99);
        Assert.Equal(1, actor.Level);
        Assert.Equal(99, actor.Experience);
        actor.Gain(202);
        Assert.Equal(3, actor.Level);
        Assert.Equal(1, actor.Experience);
        Assert.Equal(10, actor.Unspent);
        Assert.Throws<InvalidDataException>(() => actor.Gain(-1));
    }

    [Fact]
    public void NoDuplicateAwardsAtMax()
    {
        var actor = Plan().Spawn(0);
        actor.Gain(long.MaxValue);
        actor.Gain(long.MaxValue);
        Assert.Null(actor.NextCost);
        Assert.Equal(0, actor.Experience);
        Assert.Equal(495, actor.Unspent);
    }

    [Theory]
    [InlineData("INT", -1)]
    [InlineData("STR", 6)]
    [InlineData("ATK", 1)]
    [InlineData("missing", 1)]
    public void InvalidManualChange(string code, int amount)
    {
        var actor = Plan().Spawn(0);
        actor.Gain(100);
        Assert.Throws<InvalidDataException>(() => actor.Preview(new Dictionary<string, int> { [code] = amount }));
        Assert.Equal(5, actor.Unspent);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(1100)]
    public void PreviewCancelConfirmAndCap(int cap)
    {
        var stats = Stats.Select(x => x.Code == "STR" ? x with { MaxValue = cap } : x).ToArray();
        var actor = Plan(Hero with { InitialStats = new(Hero.InitialStats) { ["STR"] = cap - 1 } }, stats: stats).Spawn(0);
        actor.Gain(100);
        var change = new Dictionary<string, int> { ["STR"] = 1 };
        actor.Preview(change);
        actor.Cancel();
        Assert.Throws<InvalidOperationException>(actor.Confirm);
        actor.Preview(change);
        actor.Confirm();
        Assert.Equal(cap, actor.Value(actor.Plan.Codes.IndexOf("STR")));
        Assert.Throws<InvalidDataException>(() => actor.Preview(change));
        Assert.Equal(4, actor.Unspent);
    }

    [Theory]
    [InlineData("WeightedRandom")]
    [InlineData("FixedRatio")]
    [InlineData("Custom")]
    public void RedistributesAfterCapAndKeepsRemainder(string mode)
    {
        var weights = new GrowthWeight(new() { ["STR"] = 3, ["CON"] = 1, ["INT"] = 0 });
        var actor = Plan(Pet with
        {
            Weights = weights,
            InitialStats = new(Pet.InitialStats) { ["STR"] = 999, ["CON"] = 996 }
        }, Power with { Mode = mode }).Spawn(8);
        actor.Gain(long.MaxValue);
        Assert.Equal(1, actor.Allocated[actor.Plan.Codes.IndexOf("STR")]);
        Assert.Equal(4, actor.Allocated[actor.Plan.Codes.IndexOf("CON")]);
        Assert.Equal(5, actor.Spent);
        Assert.Equal(94, actor.Unspent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoEffectiveWeightRetainsPoints(bool full)
    {
        var t = full ? Pet with { InitialStats = Pet.InitialStats.Keys.ToDictionary(x => x, _ => 1000) }
            : Pet with { Weights = new(new()) };
        var actor = Plan(t).Spawn(5);
        actor.Gain(long.MaxValue);
        Assert.Equal(99, actor.Unspent);
    }

    [Fact]
    public void IdenticalSeedsAndIncrementalGainMatch()
    {
        var plan = Plan(Pet);
        var batch = plan.Spawn(123);
        var step = plan.Spawn(123);
        batch.Gain(long.MaxValue);
        foreach (var cost in plan.Costs) step.Gain(cost);
        Assert.Equal(batch.Allocated, step.Allocated);
        Assert.Equal(batch.History.SelectMany(x => x.Added), step.History.SelectMany(x => x.Added));
    }

    [Fact]
    public void FixedRatioUsesRelativeWeights()
    {
        var actor = Plan(Pet with { Weights = new(new() { ["AGI"] = 2, ["CON"] = 1 }) },
            Power with { Mode = "FixedRatio" }).Spawn(1);
        actor.Gain(long.MaxValue);
        Assert.Equal(66, actor.Allocated[actor.Plan.Codes.IndexOf("AGI")]);
        Assert.Equal(99, actor.Spent);
    }

    [Fact]
    public void InstancesDoNotShareGrowthOrTemplateEdits()
    {
        var t = Hero with { InitialStats = new(Hero.InitialStats) };
        var actor = Plan(t).Spawn(42);
        var pet = Plan(Pet).Spawn(42);
        t.InitialStats["STR"] = 900;
        pet.Gain(300);
        Assert.IsType<PetInstance>(pet);
        Assert.Equal(1, actor.Level);
        Assert.Equal(1, actor.Value(actor.Plan.Codes.IndexOf("STR")));
        Assert.NotEqual(actor.Id, pet.Id);
    }

    [Fact]
    public void SimulationStatisticsAndIsolation()
    {
        var plan = Plan(Pet);
        var original = plan.Spawn(42);
        var run = GrowthSimulation.Run(plan, 100, 42, 1000, default);
        Assert.Equal(1, original.Level);
        Assert.Empty(original.History);
        Assert.Equal(99, run.First.Spent);
        Assert.Equal(1d, run.Statistics.Sum(x => x.Share), 8);
        Assert.All(run.Statistics, s => Assert.Equal(1000, s.Distribution.Values.Sum()));
        Assert.Throws<OperationCanceledException>(() => GrowthSimulation.Run(plan, 100, 42, 10000, new(true)));
        Assert.Throws<InvalidDataException>(() => GrowthSimulation.Run(plan, 101, 42, 1, default));
    }

    [Fact]
    public void TablesAndExpressionLimits()
    {
        Assert.Equal(99, Rows.OfType<LevelCurve>().Single(c => c.Requirements != null).Compile().Length);
        Assert.Throws<InvalidDataException>(() => (Curve with { Expression = "LV - 1" }).Compile());
        Assert.Throws<InvalidDataException>(() => (Curve with { Expression = "STR" }).Compile());
        Assert.Throws<InvalidDataException>(() => Plan(Hero, Manual with { PointsOverride = 3 }));
    }

    [Fact]
    public async Task TemplatesRoundTripReopenAndRollback()
    {
        var catalog = await Open();
        var rows = await catalog.GrowthAsync();
        Assert.Equal(4, rows.Count(x => x.Kind == "character"));
        Assert.Equal(12, rows.OfType<PetTemplate>().Count());
        Assert.Equal(6, rows.OfType<GrowthProfile>().Count());
        Assert.All(rows, x => Assert.Equal("Custom", x.SourceType));
        var json = await catalog.ExportGrowthAsync("pet");
        await catalog.ImportGrowthAsync(json, "pet");
        var bad = JsonNode.Parse(json)!;
        bad[0]!["name"] = "不應儲存";
        bad[1]!["growthProfileId"] = "missing";
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.ImportGrowthAsync(bad.ToJsonString(), "pet"));
        Assert.Equal(json, await catalog.ExportGrowthAsync("pet"));
        await catalog.SaveGrowthAsync(Pet with { Name = "自訂名字" }, false);
        Assert.Equal("自訂名字", (await (await Open()).GrowthAsync()).Single(r => r.Id == Pet.Id).Name);
    }

    [Theory]
    [InlineData("FixedRatio")]
    [InlineData("WeightedRandom")]
    public async Task ReopenContinuesSameSequence(string mode)
    {
        await Open();
        var storage = new CharacterStore(this);
        var pet = Plan(Pet, Power with { Mode = mode }).Spawn(64);
        pet.Gain(2500);
        await storage.SaveAsync(pet, 0);
        var (loaded, revision) = await new CharacterStore(this).LoadAsync(pet.Id);
        Assert.IsType<PetInstance>(loaded);
        Assert.Equal(1, revision);
        loaded.Gain(long.MaxValue);
        pet.Gain(long.MaxValue);
        Assert.Equal(pet.Allocated, loaded.Allocated);
        Assert.Equal(99, loaded.History.Count);
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.SaveAsync(pet, 0));
    }

    [Fact]
    public async Task TemplateEditDoesNotChangeOwnedCharacter()
    {
        var catalog = await Open();
        var actor = await catalog.SpawnAsync(Hero.Id, Defaults, 1);
        actor.Gain(100);
        actor.Preview(new Dictionary<string, int> { ["STR"] = 3 });
        actor.Confirm();
        var storage = new CharacterStore(this);
        await storage.SaveAsync(actor, 0);
        await catalog.SaveGrowthAsync(Hero with { Name = "新名字", Enabled = false }, false);
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.SpawnAsync(Hero.Id, Defaults, 1));
        var (loaded, _) = await storage.LoadAsync(actor.Id);
        Assert.Equal(Hero.Name, loaded.Plan.Name);
        Assert.Equal(3, loaded.Spent);
        Assert.Equal(2, loaded.Unspent);
        Assert.Equal(2, loaded.Level);
    }

    [Fact]
    public async Task ResearchIsNotAppliedToFormalGrowth()
    {
        var catalog = await Open();
        var actor = Plan().Spawn(1);
        var formal = await catalog.CharacterStatsAsync(actor, 1, 0);
        Assert.Null(formal.Evaluate("HP"));
        Assert.Null(formal.Evaluate("SP"));
        var pc = Fixture<PcResearch>("pc-research");
        Assert.NotNull(pc.Trial("ATK", "地", new Dictionary<string, decimal> { ["LV"] = 1, ["STR"] = 1 }));
        Assert.Null(formal.Evaluate("ATK"));
        await catalog.SaveFormulaAsync(new FormulaDefinition
        {
            Id = "demo", Code = "demo", Kind = "formula", Category = "自訂", TargetStatId = "stat.atk",
            Name = "測試", Description = "測試", Enabled = true, Version = 1, SourceType = "Custom",
            VerificationStatus = "Approved", Expression = "LV + FINAL.STR + ELEMENT + CLASS + REBIRTH_COUNT"
        }, true);
        actor.Gain(100);
        var recalculated = await catalog.CharacterStatsAsync(actor, 1, 0);
        recalculated.AddBonus("STR", "demo", BonusLayer.Equipment, 5);
        Assert.Equal(9m, recalculated.Evaluate("ATK"));
    }
}
