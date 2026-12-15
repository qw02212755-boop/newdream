using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public class ExpressionTests
{
    [Theory]
    [InlineData("1+2*(3+4)/2", "8")]
    [InlineData("-2^2 + 2^3^2", "508")]
    [InlineData("2^-2 + +.25", "0.5")]
    [InlineData("MAX(2,MIN(9,ABS(-4)))", "4")]
    [InlineData("ROUND(-2.5)+CEIL(2.2)-FLOOR(-1.1)", "2")]
    [InlineData("CLAMP(POW(3,2),1,8)+SQRT(16)", "12")]
    [InlineData("IF(2>1 && 1!=0 && !(2<=1),7,1/0)", "7")]
    [InlineData("IF(1==2 || 0,1/0,6)", "6")]
    [InlineData("0 && 1/0 || 1 || 1/0", "1")]
    [InlineData("SQRT(2)", "1.4142135623731")]
    public void Expressions(string expression, string expected)
    {
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture),
            MathExpression.Parse(expression).Evaluate(_ => null));
    }

    [Theory]
    [InlineData("1/0")]
    [InlineData("IF(1,2)")]
    [InlineData("System.IO.File()")]
    [InlineData("1;2")]
    [InlineData("1 + ")]
    [InlineData("SQRT(-1)")]
    [InlineData("10^100")]
    [InlineData("CLAMP(1,3,0)")]
    public void RejectUnsafeOrInvalid(string text) =>
        Assert.Throws<InvalidDataException>(() => MathExpression.Parse(text).Evaluate(_ => null));

    [Fact]
    public void LimitsAndCache()
    {
        Assert.Throws<InvalidDataException>(() => MathExpression.Parse(new string('-', 40) + "1"));
        Assert.Throws<InvalidDataException>(() => MathExpression.Parse(string.Join("+", Enumerable.Repeat("1", 150))));
        Assert.Throws<InvalidDataException>(() => MathExpression.Parse(new string('1', 2049)));
        Assert.Same(MathExpression.Parse("LV+1"), MathExpression.Parse("LV+1"));
        Assert.NotSame(MathExpression.Parse("LV+1"), MathExpression.Parse("LV+2"));
    }
}

public class FormulaTests : IDbContextFactory<GameDbContext>, IDisposable
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json"));
    private static readonly StatDefinition[] Stats =
        JsonSerializer.Deserialize<StatDefinition[]>(Fixture("stats"), JsonSerializerOptions.Web)!;
    private readonly string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    public GameDbContext CreateDbContext() => new(new DbContextOptionsBuilder<GameDbContext>()
        .UseSqlite($"Data Source={path};Pooling=False").Options);
    public void Dispose() => File.Delete(path);

    private async Task<ContentCatalog> Open()
    {
        using var db = CreateDbContext();
        await db.Database.MigrateAsync();
        var catalog = new ContentCatalog(new SqliteContentStore(this));
        await catalog.ImportStatsAsync(Fixture("stats"), true);
        return catalog;
    }

    private static FormulaDefinition Rule(string code, string expression) => new()
    {
        Id = code, Name = code, Code = code, Description = "測試公式", Kind = "formula",
        SourceType = "Custom", VerificationStatus = "Approved", Category = "測試",
        TargetStatId = "stat." + code.ToLowerInvariant(), Version = 1, Enabled = true,
        Expression = expression
    };

    [Theory]
    [InlineData("ATK")]
    [InlineData("FINAL.ATK")]
    [InlineData("BASE.HP")]
    [InlineData("DERIVED.STR")]
    [InlineData("IF(1,2,UNKNOWN)")]
    public void RejectInvalidVariables(string expression) =>
        Assert.Throws<InvalidDataException>(() => new FormulaEngine(Stats, [Rule("ATK", expression)]));

    [Fact]
    public void EscapedCodesAndExplicitContext()
    {
        var stat = Stats[0] with { Code = "額外-點]數" };
        var expression = MathExpression.StatVariable("BASE", stat.Code) + " + CTX.LEVEL";
        var engine = new FormulaEngine([stat, Stats.Single(x => x.Code == "HP")], [Rule("HP", expression)],
            new Dictionary<string, decimal> { ["LEVEL"] = 3 });
        Assert.Equal(5m, engine.Evaluate("HP", _ => 2));
    }

    [Fact]
    public void DeterministicRoundingAndBounds()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var rule = Rule("DEF", "1.5") with { RoundingMode = "Round", MinValue = -1, MaxValue = 2 };
            var engine = new FormulaEngine(Stats, [rule]);
            Assert.Equal(2m, engine.Evaluate("DEF", _ => null));
            Assert.Equal(-1m, rule.Finish(-8));
            Assert.Equal(2m, rule.Finish(100));
            Assert.Null(rule.Finish(null));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void RejectIndirectCycle() => Assert.Throws<InvalidDataException>(() =>
        new FormulaEngine(Stats, [Rule("ATK", "DEF"), Rule("DEF", "HP"), Rule("HP", "ATK")]));

    [Fact]
    public void DependencyLayersAndShortCircuit()
    {
        var engine = new FormulaEngine(Stats,
            [Rule("ATK", "DERIVED.DEF + FINAL.DEF + BASE.STR + FINAL.STR"),
             Rule("DEF", "CTX.LV + EXTRA"), Rule("HP", "IF(1,42,SP)"), Rule("SP", "1/0")],
             new Dictionary<string, decimal> { ["LV"] = 5, ["EXTRA"] = 1 });
        Assert.Equal(new[] { "DEF", "ATK" }, engine.DependenciesOf("ATK"));
        Assert.True(engine.Order.ToList().IndexOf("DEF") < engine.Order.ToList().IndexOf("ATK"));
        var values = new StatContainer(Stats, engine);
        values.SetBase("STR", 10);
        values.AddBonus("STR", "ring", BonusLayer.Equipment, 2);
        values.AddBonus("DEF", "buff", BonusLayer.Status, 3);
        values.AddBonus("ATK", "skill", BonusLayer.Passive, 4);
        Assert.Equal(41m, values.Evaluate("ATK"));
        Assert.Equal(42m, values.Evaluate("HP"));
        Assert.Null(values.Evaluate("SPD"));
    }

    [Fact]
    public async Task DynamicStatVersionRestoreAndRestart()
    {
        var catalog = await Open();
        await catalog.SaveStatAsync(Stats[0] with { Id = "extra", Code = "EXTRA", DefaultValue = 15 }, true);
        var rule = Rule("ATK", "EXTRA + 1");
        await catalog.SaveFormulaAsync(rule, true);
        Assert.Equal(16m, (await catalog.CreateContainerAsync(new Dictionary<string, decimal>())).Evaluate("ATK"));
        await catalog.SaveFormulaAsync(rule with { Expression = "EXTRA + 2" }, false);
        Assert.Equal(17m, (await catalog.CreateContainerAsync(new Dictionary<string, decimal>())).Evaluate("ATK"));
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.SaveFormulaAsync(rule, false));
        await catalog.RestoreFormulaAsync(rule.Id, 1, 2);
        var restored = Assert.Single(await (await Open()).FormulasAsync());
        Assert.Equal(3, restored.Version);
        Assert.Equal(2, restored.History.Length);
        Assert.Equal(rule.Expression, restored.Expression);
    }

    [Fact]
    public async Task RoundTripAndAtomicValidation()
    {
        var catalog = await Open();
        var rule = Rule("HP", "STR + 1");
        await catalog.SaveFormulaAsync(rule, true);
        var json = await catalog.ExportFormulasAsync();
        await catalog.ImportFormulasAsync(json);
        Assert.Equal(json, await catalog.ExportFormulasAsync());
        var bad = JsonSerializer.Serialize(new[] { rule with { Expression = "2" }, Rule("ATK", "MISSING") },
            JsonSerializerOptions.Web);
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.ImportFormulasAsync(bad));
        Assert.Equal(json, await catalog.ExportFormulasAsync());
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.SaveStatAsync(Stats[0] with { Code = "OTHER" }, false));
    }

    [Fact]
    public async Task ResearchNeverActivates()
    {
        var catalog = await Open();
        var rule = Rule("ATK", "123") with { Research = true };
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.SaveFormulaAsync(rule, true));
        await catalog.SaveFormulaAsync(rule with { Enabled = false }, true);
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.SaveFormulaAsync(rule with { Research = false }, false));
        Assert.Null((await catalog.CreateContainerAsync(new Dictionary<string, decimal>())).Evaluate("ATK"));
    }

    [Theory]
    [InlineData("地", 160, 278, 160, 242, 178)]
    [InlineData("水", 160, 218, 160, 222, 178)]
    [InlineData("火", 220, 218, 180, 222, 178)]
    [InlineData("風", 160, 218, 160, 222, 228)]
    public void CandidateTotals(string element, params int[] expected)
    {
        var pc = JsonSerializer.Deserialize<PcResearch>(Fixture("pc-research"), JsonSerializerOptions.Web)!;
        var input = new Dictionary<string, decimal>
            { ["LV"] = 100, ["STR"] = 10, ["CON"] = 10, ["INT"] = 10, ["WIS"] = 10, ["AGI"] = 10, ["H"] = 0 };
        var keys = new[] { "ATK", "DEF", "MATK", "MDEF", "SPD" };
        for (int i = 0; i < keys.Length; i++)
            Assert.Equal(expected[i], decimal.Round(pc.Trial(keys[i], element, input)!.Value, MidpointRounding.AwayFromZero));
        Assert.Equal(400m, pc.Trial("HP", element, input));
        Assert.Null(pc.Trial("SP", element, input));
    }
}
