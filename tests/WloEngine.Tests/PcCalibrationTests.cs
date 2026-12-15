using System.Text.Json;
using WloEngine.Application;
using WloEngine.Domain;
using Xunit;

namespace WloEngine.Tests;

// 純數學試算，未讀取原版程式、資料檔或實機面板。
public class PcCalibrationTests
{
    private static T Read<T>(string name) => JsonSerializer.Deserialize<T>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json")),
        JsonSerializerOptions.Web)!;
    private readonly PcResearch pc = Read<PcResearch>("pc-research");
    private static readonly int[] Levels = [1, 10, 50, 100, 150, 180, 199];
    private static readonly int[] Points = [0, 1, 2, 3, 5, 10, 50, 100, 200, 500, 1000];

    private static Dictionary<string, decimal> Inputs(int level, int n) => new()
    {
        ["LV"] = level, ["STR"] = n, ["CON"] = n, ["INT"] = n, ["WIS"] = n, ["AGI"] = n, ["H"] = 0
    };

    [Theory]
    [InlineData("地", "1.4,2.6,1.4,2.2,1.6")]
    [InlineData("水", "1.4,2,1.4,2,1.6")]
    [InlineData("火", "2,2,1.6,2,1.6")]
    [InlineData("風", "1.4,2,1.4,2,2.1")]
    public void SyntheticBareStats(string element, string coefficients)
    {
        var model = new PcCalibration(pc);
        var k = coefficients.Split(',').Select(x => decimal.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        decimal[] factors = [2m, 1.75m, 2m, 2.2m, 1.8m];
        string[] stats = ["STR", "CON", "INT", "WIS", "AGI"];
        foreach (int level in Levels)
        foreach (int n in Points)
        for (int i = 0; i < stats.Length; i++)
        {
            var key = PcCalibration.Codes[i];
            var values = Inputs(level, n);
            decimal expected = level * k[i] + n * factors[i];
            Assert.Equal(expected, pc.Trial(key, element, values));
            Assert.Equal(expected, model.Predict(PcCalibration.Sample, key, element, values));
            int step = n == 1000 ? -1 : 1;
            values[stats[i]] += step;
            Assert.Equal(expected + factors[i] * step, pc.Trial(key, element, values));
            values[stats[i]] -= step;
            values["LV"] += 1;
            Assert.Equal(expected + k[i], pc.Trial(key, element, values));
        }
    }

    [Fact]
    public void CorrectedMdefAndLimitedSourceCoverage()
    {
        var model = new PcCalibration(pc);
        foreach (var element in pc.Elements.Keys)
        {
            var inputs = Inputs(100, 10);
            Assert.Equal(element == "地" ? 242m : 222m, model.Predict("TW01", "MDEF", element, inputs));
            Assert.Equal(element == "地" ? 242m : 222m, model.Predict(PcCalibration.Sample, "MDEF", element, inputs));
            Assert.Equal("CoefficientMatched",
                model.Status(PcCalibration.Sample, "MDEF", element));
            Assert.Equal(element == "風" ? 222m : (decimal?)null, model.Predict("TW02", "MDEF", element, inputs));
            Assert.Null(model.Predict("TW03", "ATK", element, inputs));
        }
    }

    [Fact]
    public void TwentyLevelCoefficientsMatchWithoutRuntimeEvidence()
    {
        var model = new PcCalibration(pc);
        int count = 0;
        foreach (var element in pc.Elements.Keys)
        foreach (var code in PcCalibration.Groups.Keys)
        {
            Assert.Equal(model.Coefficient("TW01", code, element), model.Coefficient("WloEngine", code, element));
            Assert.Equal("CoefficientMatched", model.Status("TW01", code, element));
            Assert.Equal("CoefficientMatched", model.Status(PcCalibration.Sample, code, element));
            Assert.Equal(element == "風" ? "CoefficientMatched" : "Unknown", model.Status("TW02", code, element));
            count++;
        }
        Assert.Equal(20, count);
    }

    [Fact]
    public void DifferentSourceValuesConflictEvenForNonMdef()
    {
        var model = new PcCalibration(pc);
        pc.Elements["風"]["MDEF_K"] = 2.2m;
        Assert.Equal("Conflict", model.Status("TW02", "MDEF", "風"));
        Assert.Equal("Conflict", model.Status(PcCalibration.Sample, "MDEF", "風"));
        pc.Candidates["ATK"] = "LV * ATK_K + STR * 3";
        Assert.Equal("Conflict", model.Status("TW01", "ATK", "火"));
        Assert.Equal("CoefficientMatched", model.Status("TW01", "DEF", "火"));
    }

    [Fact]
    public void IncompleteOrUnknownSourcesDoNotMatch()
    {
        var model = new PcCalibration(pc);
        Assert.Equal("Unknown", model.Status("missing", "ATK", "風"));
        Assert.Equal("Unknown", model.Status("TW01", "ATK", "未知"));
        Assert.Equal("Unknown", model.Status("TW03", "MDEF", "地"));
        pc.Elements["水"].Remove("MDEF_K");
        Assert.Equal("Unknown", model.Status("TW01", "MDEF", "水"));
        pc.Candidates.Remove("ATK");
        Assert.Equal("Unknown", model.Status(PcCalibration.Sample, "ATK", "地"));
    }

    [Fact]
    public void HalfPointsAndOrder()
    {
        var n = pc.Trial("DEF", "水", Inputs(100, 6));
        Assert.Equal(210.5m, n);
        Assert.Equal(211m, PcCalibration.Round(n, "Away"));
        Assert.Equal(210m, PcCalibration.Round(n, "Even"));
        Assert.Equal(210m, PcCalibration.Round(n, "Floor"));
        Assert.Equal(211m, PcCalibration.Round(n, "Ceil"));
        var before = MathExpression.Parse("ROUND(2.6) + ROUND(1.75)").Evaluate(_ => null);
        var after = PcCalibration.Round(pc.Trial("DEF", "地", Inputs(1, 1)), "Away");
        Assert.Equal(5m, before);
        Assert.Equal(4m, after);
    }

    [Fact]
    public void HpNumbersDoNotDefineSampleOperationOrder()
    {
        var model = new PcCalibration(pc);
        var values = Inputs(100, 10);
        Assert.Equal(400m, model.Predict("TW03", "HP", "地", values));
        values["H"] = 7;
        Assert.Equal(407m, pc.Trial("HP", "地", values));
        Assert.Null(model.Predict(PcCalibration.Sample, "HP", "地", values));
        foreach (string source in new[] { PcCalibration.Sample, "TW01", "TW02", "TW03", "WloEngine" })
            Assert.Null(model.Predict(source, "SP", "地", values));
    }

    [Fact]
    public void ManualObservationIsNotRuntimeVerification()
    {
        var model = new PcCalibration(pc);
        var csv = model.Csv(PcCalibration.Sample, "風", Inputs(100, 10),
            new Dictionary<string, decimal?> { ["MDEF"] = 242 }, "Raw", "A", "", null, "=1+1");
        Assert.Contains("222,20,\"'=1+1\",\"CoefficientMatched\",\"MDEF\"", csv);
        Assert.DoesNotContain("RuntimeVerified", csv);
        var sp = csv.Split("\r\n").Single(s => s.Contains("\"SP\""));
        Assert.Equal("", sp.Split(',')[20]);
        Assert.Equal("", sp.Split(',')[21]);
    }

    [Fact]
    public void ResearchDoesNotBindOrChangeStats()
    {
        var stats = Read<StatDefinition[]>("stats");
        var engine = new FormulaEngine(stats, []);
        var bare = new StatContainer(stats, engine);
        var model = new PcCalibration(pc);
        foreach (var stat in stats.Where(x => x.Category == "Base"))
        {
            bare.SetBase(stat.Code, 1000);
            Assert.Throws<InvalidDataException>(() => bare.SetBase(stat.Code, 1001));
            Assert.Equal(1000m, bare.Evaluate(stat.Code));
        }
        foreach (var code in PcCalibration.Codes)
        {
            model.Predict(PcCalibration.Sample, code, "地", Inputs(199, 1000));
            Assert.Null(bare.Evaluate(code));
        }
        Assert.Empty(engine.Order);
    }
}
