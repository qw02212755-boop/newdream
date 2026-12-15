using System.Text.Json;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public class GrowthResearchTests
{
    static T Fixture<T>(string name) => JsonSerializer.Deserialize<T>(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json")), JsonSerializerOptions.Web)!;

    static Observation Pet(int level, string instance = "a", int? str = null) => new("PET", new()
    {
        ["SampleId"] = instance + level,
        ["TemplateId"] = "pet.test05",
        ["InstanceId"] = instance,
        ["GameVersion"] = "CUSTOM",
        ["ObservationType"] = "Synthetic",
        ["Sequence"] = level.ToString(),
        ["Level"] = level.ToString(),
        ["Loadout"] = "Bare",
        ["GrowthCause"] = "Natural",
        ["Element"] = "地",
        ["RebirthCount"] = "0",
        ["CurrentSTR"] = (str ?? level).ToString(),
        ["CurrentCON"] = "1",
        ["CurrentINT"] = "1",
        ["CurrentWIS"] = "10",
        ["CurrentAGI"] = "1"
    });

    static PetReport Report(params Observation[] rows) => Assert.Single(PetGrowthAnalyzer.Analyze(rows));

    [Fact]
    public void SyntheticEndpointsOnly()
    {
        var end = Pet(100, "a", 40);
        end.Fields["CurrentAGI"] = "61";
        var p = Report(end, Pet(1));
        var i = Assert.Single(p.Intervals);
        Assert.Equal(new long[] { 39, 0, 0, 0, 60 }, i.Delta);
        Assert.Equal(1, i.PerLevel);
        Assert.Equal(39d / 99, p.Statistics.First().ObservedDistribution);
        Assert.Null(p.Statistics.First().Lower95);
    }

    [Fact]
    public void IndividualRatesAndInterval()
    {
        var b = Pet(3, "b", 1);
        b.Fields["CurrentCON"] = "3";
        var p = Report(Pet(1), Pet(2), Pet(1, "b"), b);
        Assert.Equal(2, p.Individuals);
        Assert.Equal(3, p.Levels);
        var s = p.Statistics[0];
        Assert.Equal(1d / 3, s.ObservedDistribution);
        Assert.Equal(.5, s.EstimatedGrowthWeight);
        Assert.Equal(.5, s.Median);
        Assert.Equal(.5, s.Mean);
        Assert.Equal(Math.Sqrt(.5), s.Deviation);
        Assert.Equal(1.48, s.Upper95!.Value, 6);
    }

    [Theory]
    [InlineData("GameVersion", "OTHER")]
    [InlineData("Build", "2")]
    [InlineData("RebirthCount", "1")]
    [InlineData("Class", "職業")]
    [InlineData("ObservationType", "Real")]
    public void NoCrossing(string key, string value)
    {
        var end = Pet(10);
        end.Fields[key] = value;
        var p = PetGrowthAnalyzer.Analyze([Pet(1), end]);
        Assert.Equal(2, p.Length);
        Assert.All(p, x => Assert.Empty(x.Intervals));
    }

    [Theory]
    [InlineData("CurrentINT", "", "Unknown")]
    [InlineData("GrowthCause", "Reset", "Reset")]
    [InlineData("GrowthCause", "Item", "Item")]
    [InlineData("GrowthCause", "Manual", "Manual")]
    [InlineData("CurrentINT", "1000", "上限")]
    [InlineData("Loadout", "Equipped", "裝備")]
    [InlineData("BonusSources", "Status", "狀態")]
    public void Exclusions(string k, string v, string reason)
    {
        var x = Pet(5);
        x.Fields[k] = v;
        var p = Report(Pet(1), x);
        Assert.Empty(p.Intervals);
        Assert.Contains(reason, p.Warnings.First());
    }

    [Fact]
    public void NoDoubleCounting()
    {
        var overlap = Pet(4);
        overlap.Fields["Sequence"] = "7";
        var p = Report(Pet(1), Pet(6), overlap, Pet(8));
        Assert.Equal(5, p.Levels);
        Assert.Equal(2, p.Warnings.Length);
    }

    static Observation Exp(int level, int actual) => new("LEVEL", new()
    {
        ["GameVersion"] = "CUSTOM",
        ["ObservationType"] = "Synthetic",
        ["SampleId"] = "l" + level,
        ["LevelBefore"] = level.ToString(),
        ["NextLevelRequired"] = actual.ToString()
    });

    [Fact]
    public void ErrorsAndZero()
    {
        var p = Assert.Single(ExperienceCurveAnalyzer.Analyze([Exp(1, 0), Exp(2, 250)], [100, 200]));
        Assert.Equal(2, p.Count);
        Assert.Equal(75, p.MeanError);
        Assert.Equal(100, p.MaximumError);
        Assert.Null(p.Results[0].Relative);
        Assert.Equal(.2m, p.Results[1].Relative);
        Assert.Equal(0, ExperienceCurveAnalyzer.Analyze([Exp(2, 200)], [], "LV*100")[0].MeanError);
    }

    [Theory]
    [InlineData("2", 100L)]
    [InlineData("4", null)]
    public void PreserveIntervals(string after, long? expected)
    {
        var x = Exp(1, 0);
        x.Fields.Remove("NextLevelRequired");
        x.Fields["LevelAfter"] = after;
        x.Fields["CurrentExpBefore"] = "10";
        x.Fields["CurrentExpAfter"] = "30";
        x.Fields["ExpGained"] = "120";
        var r = ExperienceCurveAnalyzer.Analyze([x], [100])[0].Results[0];
        Assert.Equal(100, r.IntervalTotal);
        Assert.Equal(expected, r.Actual);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundTrip(bool json)
    {
        var x = Pet(2);
        x.Fields["Notes"] = " =危險,全形\"";
        var text = ObservationFile.Export("PET", [x], json);
        if (!json) Assert.Contains("' =危險", text);
        var y = Assert.Single(ObservationFile.Parse("PET", text, json, []));
        foreach (var (k, v) in x.Fields) Assert.Equal(v, y[k]);
        Assert.Throws<InvalidDataException>(() => ObservationFile.Parse("PET", text, json, [x]));
    }

    [Fact]
    public void LegacyAndBadLine()
    {
        const string csv = "SampleId,GameVersion,Level\na,old,2";
        var rows = ObservationFile.Parse("PET", csv, false, []);
        Assert.Empty(Report(rows).Intervals);
        Assert.Contains("3", Assert.Throws<InvalidDataException>(() => ObservationFile.Parse("PET", csv + "\nb,old,-1", false, [])).Message);
    }

    [Fact]
    public void IsolatedStorageAndRollback()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new ResearchStore(dir.FullName);
            store.Insert([Pet(1)]);
            Assert.Throws<InvalidDataException>(() => store.Insert([Pet(2), Pet(1)]));
            var invalid = Pet(4);
            invalid.Fields["Notes"] = "password=forbidden";
            Assert.Throws<InvalidDataException>(() => store.Insert([Pet(3), invalid]));
            Assert.Equal(Pet(1).Key, Assert.Single(new ResearchStore(dir.FullName).Read()).Key);
            Assert.Equal("growth-research.db", Assert.Single(dir.GetFiles()).Name);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void ModelsLeaveUnknownAndDefinitionsIntact()
    {
        var stats = Fixture<StatDefinition[]>("stats");
        var before = JsonSerializer.Serialize(stats);
        var models = new ObservationComparison(Fixture<PcResearch>("pc-research"), stats, []).Compare(Pet(100)).ToArray();
        Assert.Null(models.Single(m => m.Code == "HP").Community);
        var sp = models.Single(m => m.Code == "SP");
        Assert.Null(sp.Community);
        Assert.Null(sp.Active);
        Assert.Null(sp.Hypothesis);
        Assert.Equal(242, models.Single(m => m.Code == "MDEF").Community);
        Assert.Equal(before, JsonSerializer.Serialize(stats));
    }

    [Theory]
    [InlineData("character.test01", "Manual", 495)]
    [InlineData("pet.test05", "FixedRatio", 99)]
    [InlineData("pet.test05", "WeightedRandom", 99)]
    public void SyntheticFromCurrentPlans(string id, string mode, int points)
    {
        var data = Fixture<ContentDefinition[]>("growth-seeds");
        var template = data.OfType<CharacterTemplate>().Single(t => t.Id == id);
        var profile = data.OfType<GrowthProfile>().Single(p => p.Id == template.GrowthProfileId);
        var curve = data.OfType<LevelCurve>().Single(c => c.Id == template.LevelCurveId);
        var plan = GrowthPlan.Create(template, profile with { Mode = mode }, curve, Fixture<StatDefinition[]>("stats"), Fixture<GrowthDefaults>("growth"));
        var actor = GrowthSimulation.Run(plan, 100, 42, 1, default).First;
        var record = Exp(1, 100);
        record.Fields["LevelAfter"] = "100";
        record.Fields["PointsAwarded"] = (actor.Spent + actor.Unspent).ToString();
        Assert.Equal(points, ExperienceCurveAnalyzer.Analyze([record], curve.Compile())[0].Results[0].Award);
        if (template is not PetTemplate) return;
        var start = Pet(1);
        var end = Pet(100);
        foreach (var k in PetGrowthAnalyzer.Codes)
        {
            var i = plan.Codes.IndexOf(k);
            start.Fields["Current" + k] = plan.Initial[i].ToString();
            end.Fields["Current" + k] = actor.Value(i).ToString();
        }
        Assert.Equal(points, Report(start, end).Intervals.Single().Total);
    }

    [Fact]
    public void FilterCannotHideReset()
    {
        var a = Pet(1);
        var b = Pet(2);
        b.Fields["GrowthCause"] = "Reset";
        var c = Pet(3);
        Assert.Empty(PetGrowthAnalyzer.Analyze([a, c], [a, b, c])[0].Intervals);
    }

    [Fact]
    public void DiscardAtMaximumDoesNotInferCost()
    {
        var x = Exp(99, 0);
        x.Fields.Remove("NextLevelRequired");
        x.Fields["LevelAfter"] = "100";
        x.Fields["MaxLevel"] = "100";
        x.Fields["MaxRule"] = "Discard";
        x.Fields["CurrentExpBefore"] = "20";
        x.Fields["CurrentExpAfter"] = "0";
        x.Fields["ExpGained"] = "9999";
        var r = ExperienceCurveAnalyzer.Analyze([x], [], "LV*100")[0].Results[0];
        Assert.Null(r.IntervalTotal);
        Assert.Null(r.Actual);
    }

    [Fact]
    public void LocalCapExcludesBiasedEndpoint()
    {
        var end = Pet(10);
        end.Fields["CapSTR"] = "10";
        Assert.Empty(Report(Pet(1),end).Intervals);
    }

    [Fact]
    public void CustomPreviewDoesNotReplaceActiveModel()
    {
        var stats = Fixture<StatDefinition[]>("stats");
        var active = new FormulaDefinition
        {
            Id="formula.test", Kind="formula", Code="test", Name="合成", Description="合成試算",
            Enabled=true, SourceType="Custom", Version=1, VerificationStatus="Approved",
            TargetStatId=stats.Single(x=>x.Code=="ATK").Id, Category="Derived", Expression="LV+STR"
        };
        var draft = active with {Id="formula.draft",Code="draft",Enabled=false,Expression="LV+STR+10"};
        var model = new ObservationComparison(Fixture<PcResearch>("pc-research"),stats,[active,draft]);
        var value = model.Compare(Pet(10)).Single(m=>m.Code=="ATK");
        Assert.Equal(20,value.Active);
        Assert.Equal(30,value.Custom["draft"]);
    }
}
