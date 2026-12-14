using Microsoft.EntityFrameworkCore;
using WloEngine.Infrastructure;
using System.Text.Json.Nodes;
using WloEngine.Application;
using WloEngine.Domain;
using Xunit;

namespace WloEngine.Tests;

public sealed class StatTests : IDbContextFactory<GameDbContext>, IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly ContentCatalog catalog;
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json"));

    public StatTests()
    {
        using var db = CreateDbContext();
        db.Database.Migrate();
        catalog = new(new SqliteContentStore(this));
    }

    public GameDbContext CreateDbContext() => new(new DbContextOptionsBuilder<GameDbContext>()
        .UseSqlite($"Data Source={path};Pooling=False").Options);

    public void Dispose() => File.Delete(path);

    private async Task<StatDefinition[]> Seed()
    {
        await catalog.ImportStatsAsync(Fixture("stats"), true);
        return await catalog.StatsAsync();
    }

    [Fact]
    public async Task SeedAndRoundTripPreserveExistingContent()
    {
        await catalog.ImportAsync(Fixture("elements"), "element");
        var elements = await catalog.ExportAsync("element");
        var stats = await Seed();
        Assert.Equal(20, stats.Length);
        Assert.Equal(5, stats.Count(s => s.Category == "Base" && s.IsAllocatable && s.MaxValue == 1000));
        Assert.Equal(7, stats.Count(s => s.IsDerived && s.FormulaId == null));
        Assert.Equal(8, stats.Count(s => s.Category == "Extension" && s.SourceType == "Custom"));
        var json = await catalog.ExportStatsAsync();
        await catalog.ImportStatsAsync(json);
        Assert.Equal(json, await catalog.ExportStatsAsync());
        Assert.Equal(elements, await catalog.ExportAsync("element"));
        Assert.Equal(4, (await catalog.ElementsAsync()).Length);
        var growth = JsonNode.Parse(Fixture("growth"))!["pointsPerLevel"]!;
        Assert.Equal(5, growth["hero"]!.GetValue<int>());
        Assert.Equal(1, growth["pet"]!.GetValue<int>());
    }

    [Fact]
    public async Task NewCategoryAndPerStatLimitSurviveReopening()
    {
        var first = (await Seed())[0];
        await catalog.SaveStatAsync(first with { MaxValue = 1200 }, false);
        var custom = first with { Id = "custom", Code = "NEW", Category = "NewCategory", SourceType = "Custom" };
        await catalog.SaveStatAsync(custom, true);
        var reopened = new ContentCatalog(new SqliteContentStore(this));
        await reopened.ImportStatsAsync(Fixture("stats"), true);
        var stats = await reopened.StatsAsync();
        Assert.Equal(21, stats.Length);
        var container = new StatContainer(stats);
        container.SetBase("NEW", 40);
        Assert.Equal(40m, container.Get("NEW").FinalValue);
        container.SetBase("STR", 1200);
        Assert.Throws<InvalidDataException>(() => container.SetBase("CON", 1200));
        await Assert.ThrowsAsync<InvalidDataException>(() => reopened.SaveStatAsync(first, false));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    [InlineData(1.5)]
    public async Task RejectInvalidBase(double value)
    {
        var stats = new StatContainer(await Seed());
        Assert.Throws<InvalidDataException>(() => stats.SetBase("INT", (decimal)value));
    }

    [Fact]
    public async Task FixedBonusesAreReversibleAndSourceIsUniquePerStat()
    {
        var stats = new StatContainer(await Seed());
        stats.SetBase("INT", 1000);
        Assert.True(stats.AddBonus("INT", "ring", BonusLayer.Equipment, 100));
        Assert.False(stats.AddBonus("int", "ring", BonusLayer.Equipment, 100));
        stats.AddBonus("INT", "skill", BonusLayer.Passive, 50);
        stats.AddBonus("INT", "buff", BonusLayer.Status, 30);
        stats.AddBonus("CON", "ring", BonusLayer.Equipment, 25);
        Assert.Equal(new StatValues(1000, 100, 50, 30, 0), stats.Get("INT"));
        Assert.Equal(1180m, stats.Get("INT").FinalValue);
        Assert.Equal(2, stats.RemoveSource("ring"));
        Assert.Equal(1080m, stats.Get("INT").FinalValue);
        Assert.True(stats.RemoveBonus("INT", "skill"));
        stats.RemoveSource("buff");
        Assert.Equal(1000m, stats.Get("INT").FinalValue);
    }

    [Fact]
    public async Task UnknownDisabledAndMissingFormula()
    {
        var stats = await Seed();
        var values = new StatContainer(stats.Select(x => x.Code == "HIT" ? x with { Enabled = false } : x));
        Assert.Throws<KeyNotFoundException>(() => values.Get("HIT"));
        Assert.Throws<KeyNotFoundException>(() => values.Get("UNKNOWN"));
        values.AddBonus("HP", "bonus", BonusLayer.Other, 10);
        Assert.Null(values.Get("HP").FinalValue);
        Assert.Null(values.Get("SP").BaseValue);
        values.SetBase("CRIT_RATE", 10.25m);
        values.SetBase("CRIT_DAMAGE", 1.5m);
        Assert.Equal(10.25m, values.Get("CRIT_RATE").FinalValue);
        Assert.Equal(1.5m, values.Get("CRIT_DAMAGE").FinalValue);
    }

    [Theory]
    [InlineData("id", "\"stat.str\"")]
    [InlineData("code", "\"str\"")]
    [InlineData("maxValue", "-1")]
    [InlineData("version", "2")]
    [InlineData("defaultValue", "1001")]
    [InlineData("isPercentage", "true")]
    public async Task InvalidSecondRowRejectsEntireBatch(string field, string value)
    {
        await Seed();
        var before = await catalog.ExportStatsAsync();
        var batch = JsonNode.Parse(before)!;
        batch[0]!["name"] = "修改";
        batch[1]![field] = JsonNode.Parse(value);
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.ImportStatsAsync(batch.ToJsonString()));
        Assert.Equal(before, await catalog.ExportStatsAsync());
    }

    [Fact]
    public async Task ImportIncrementsVersionAndRejectsStaleSnapshot()
    {
        await Seed();
        var before = await catalog.ExportStatsAsync();
        var batch = JsonNode.Parse(before)!;
        batch[0]!["maxValue"] = 1250;
        await catalog.ImportStatsAsync(batch.ToJsonString());
        Assert.Equal(2, (await catalog.StatsAsync())[0].Version);
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.ImportStatsAsync(before));
        Assert.Equal(1250m, (await catalog.StatsAsync())[0].MaxValue);
    }

    [Fact]
    public async Task DisabledCustomStatCanBeReenabledWithoutLosingItsDefinition()
    {
        var item = (await Seed()).First(x => x.Category == "Extension");
        await catalog.SaveStatAsync(item with { Enabled = false }, false);
        var disabled = (await catalog.StatsAsync()).Single(x => x.Id == item.Id);
        Assert.False(disabled.IsEnabled);
        await catalog.SaveStatAsync(disabled with { Enabled = true }, false);
        var stats = new StatContainer(await catalog.StatsAsync());
        stats.AddBonus(item.Code, "test", BonusLayer.Other, 5);
        Assert.Equal(5m, stats.Evaluate(item.Code));
        Assert.Null(stats.Evaluate("HP"));
    }

    [Fact]
    public async Task DatabaseFailureRollsBackEarlierWrites()
    {
        await Seed();
        var before = await catalog.ExportStatsAsync();
        using var db = CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_last BEFORE UPDATE ON Definitions
            WHEN NEW.Id='stat.wis'
            BEGIN SELECT RAISE(ABORT, '模擬更新失敗'); END;
            """);
        var batch = JsonNode.Parse(before)!;
        batch[0]!["name"] = "修改";
        batch[3]!["name"] = "失敗";
        await Assert.ThrowsAsync<DbUpdateException>(() => catalog.ImportStatsAsync(batch.ToJsonString()));
        Assert.Equal(before, await catalog.ExportStatsAsync());
    }
}
