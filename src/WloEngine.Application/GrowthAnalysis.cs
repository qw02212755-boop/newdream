using System.Globalization;
using WloEngine.Domain;

namespace WloEngine.Application;

public record Interval(string Instance, string From, string To, long Levels, long[] Delta)
{
    public long Total => Delta.Sum();
    public double PerLevel => (double)Total / Levels;
}
public record Distribution(string Code, long Total, double? ObservedDistribution, double? EstimatedGrowthWeight,
    double Mean, double Median, double? Deviation, double Minimum, double Maximum, double? Lower95, double? Upper95);
public record PetReport(string Cohort, int Individuals, long Levels, Interval[] Intervals, Distribution[] Statistics, string[] Warnings);

public static class PetGrowthAnalyzer
{
    public static readonly string[] Codes = ["STR", "CON", "INT", "WIS", "AGI"];
    static long? Time(Observation x) => DateTimeOffset.TryParse(x["ObservedAt"], CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal, out var t) ? t.UtcTicks : null;
    public static PetReport[] Analyze(IEnumerable<Observation> rows, IEnumerable<Observation>? archive = null)
    {
        // 篩選不得跳過已知的洗點、道具或版本切換紀錄。
        var selected = rows.Where(x => x.Kind == "PET").ToArray();
        var selectedKeys = selected.Select(x => x.Key).ToHashSet();
        var timeline = (archive ?? selected).Where(x => x.Kind == "PET")
            .ToLookup(x => (x["InstanceId"], x["TemplateId"], x["ObservationType"], x["ObservationGroupId"]));
        var breaks = new HashSet<string>();
        foreach (var series in timeline)
        {
            var timed = series.All(x => Time(x) != null);
            Observation? previous = null;
            foreach (var x in series.OrderBy(x => timed ? Time(x) : x.Number("Sequence")))
            {
                if (previous != null && (previous.Cohort != x.Cohort || !selectedKeys.Contains(previous.Key))) breaks.Add(x.Key);
                previous = x;
            }
        }
        return selected.GroupBy(x => x.Cohort).Select(g => Group(g, breaks)).ToArray();
    }

    static PetReport Group(IGrouping<string, Observation> group, HashSet<string> breaks)
    {
        var warnings = new List<string>();
        var valid = new List<Interval>();
        foreach (var animal in group.GroupBy(x => x["InstanceId"]))
        {
            var timed = animal.All(x => Time(x) != null);
            long? Order(Observation x) => timed ? Time(x) : x.Number("Sequence");
            if (animal.Any(x => animal.Key == "" || x["TemplateId"] == "" || x.Stage == "" ||
                x["ObservationType"] is "" or "Unknown" || Order(x) == null || x.Number("Level") == null) ||
                animal.GroupBy(Order).Any(g => g.Count() > 1) || (!timed && animal.Select(x => x["ObservationGroupId"]).Distinct().Count() > 1))
            {
                warnings.Add($"{animal.First()["SampleId"]} 識別、等級或時序不足或重複（Unknown）");
                continue;
            }
            long high = 0;
            Observation? previous = null;
            foreach (var x in animal.OrderBy(Order))
            {
                var level = x.Number("Level")!.Value;
                var old = previous;
                previous = x;
                var overlap = level <= high || old?.Number("Level") < high;
                high = Math.Max(level, high);
                if (old == null) continue;
                var pair = new[] { old, x };
                var delta = Codes.Select(k => x.Number("Current" + k) - old.Number("Current" + k)).ToArray();
                string? reason = breaks.Contains(x.Key) ? "中間紀錄被篩除或版本、階段改變" : overlap ? "區間重疊或等級矛盾" :
                    old["ObservationGroupId"] != x["ObservationGroupId"] ? "觀測組變動" :
                    x["GrowthCause"] != "Natural" ? "非自然或原因未知 " + x["GrowthCause"] :
                    pair.Any(o => o["Loadout"] != "Bare" || o["BonusSources"] != "") ? "裝備、狀態或裸裝未確認" :
                    delta.Any(n => n == null) ? "能力缺漏 Unknown" :
                    delta.Any(n => n < 0) ? "能力下降" :
                    pair.Any(o => Codes.Any(k => o.Number("Current" + k) >= (o.Number("Cap" + k) ?? o.Number("StatCap") ?? 1000))) ? "達上限，分布可能偏差" : null;
                if (reason != null) warnings.Add($"{x["SampleId"]} {reason}");
                else valid.Add(new(animal.Key, old["SampleId"], x["SampleId"], level - old.Number("Level")!.Value, delta.Select(n => n!.Value).ToArray()));
            }
        }
        var animals = valid.GroupBy(x => x.Instance).ToArray();
        if (valid.Count == 0) warnings.Add("無可驗證區間（Unknown）");
        return new(group.Key, animals.Length, valid.Sum(x => x.Levels), valid.ToArray(),
            valid.Count == 0 ? [] : Codes.Select((code, i) => Summarize(code, i, animals)).ToArray(), warnings.ToArray());
    }

    static Distribution Summarize(string code, int i, IGrouping<string, Interval>[] animals)
    {
        var totals = animals.Select(g => new { Gain = g.Sum(x => (double)x.Delta[i]), Total = g.Sum(x => (double)x.Total), Levels = g.Sum(x => x.Levels) }).ToArray();
        var rates = totals.Select(t => t.Gain / t.Levels).Order().ToArray();
        int n = rates.Length;
        double mean = rates.Average(), sum = totals.Sum(t => t.Gain), all = totals.Sum(t => t.Total);
        double? sd = n > 1 ? Math.Sqrt(rates.Sum(x => (x - mean) * (x - mean)) / (n - 1)) : null;
        double? margin = 1.96 * sd / Math.Sqrt(n);
        return new(code, (long)sum, all > 0 ? sum / all : null, totals.Where(t => t.Total > 0).Average(t => (double?)(t.Gain / t.Total)),
            mean, (rates[(n - 1) / 2] + rates[n / 2]) / 2, sd, rates.First(), rates.Last(), mean - margin, mean + margin);
    }
}

public record ExperienceResult(Observation Row, decimal? Predicted, long? Actual, long? IntervalTotal, string Status, long? Award)
{
    public decimal? Error => (Predicted - Actual) is decimal e ? Math.Abs(e) : null;
    public decimal? Relative => Actual > 0 ? Error / Actual : null;
}
public record ExperienceReport(string Cohort, ExperienceResult[] Results)
{
    public int Count => Results.Count(x => x.Error != null);
    public decimal? MeanError => Results.Average(x => x.Error);
    public decimal? MaximumError => Results.Max(x => x.Error);
}
public static class ExperienceCurveAnalyzer
{
    public static ExperienceReport[] Analyze(IEnumerable<Observation> rows, long[] costs, string expression = "")
    {
        var formula = string.IsNullOrWhiteSpace(expression) ? null : MathExpression.Parse(expression);
        if (formula?.Variables.Any(x => x != "LV") == true) throw new InvalidDataException("僅可使用 LV");
        ExperienceResult Compare(Observation x)
        {
            var lv = x.Number("LevelBefore");
            var levels = x.Number("LevelAfter") - lv;
            var full = lv != null && lv == x.Number("MaxLevel");
            var capped = x.Number("MaxLevel") is long max && x.Number("LevelAfter") >= max;
            var total = x.Number("CurrentExpBefore") + x.Number("ExpGained") - x.Number("CurrentExpAfter");
            if (levels is null or <= 0 || total < 0 || capped && x["MaxRule"] != "Carry") total = null;
            var actual = x.Number("NextLevelRequired") ?? (levels == 1 ? total : null);
            decimal? predicted = null;
            if (lv is long l && !full)
                predicted = formula != null ? formula.Evaluate(_ => l) : l <= costs.Length ? costs[l - 1] : null;
            if (predicted is < 0 or > 1000000000000000) throw new InvalidDataException("候選經驗需求超出範圍");
            var award = x.Number("PointsAwarded");
            if (award == null && x["GrowthCause"] == "Natural" && x["BonusSources"] == "" && levels > 0)
            {
                var change = x.Number("UnspentAfter") + x.Number("AllocatedAfter") - x.Number("UnspentBefore") - x.Number("AllocatedBefore");
                if (change >= 0) award = change;
            }
            if (levels == 1 && total != null && actual != total) return new(x, null, actual, total, "需求與收支矛盾", award);
            return new(x, predicted, actual, total, full ? "滿級" : levels > 1 ? "跨級，逐級需求 Unknown" :
                actual == null || predicted == null ? "Unknown" : "可比較", award);
        }
        return rows.Where(x => x.Kind == "LEVEL").GroupBy(x => x.Cohort).Select(g => new ExperienceReport(g.Key, g.Select(Compare).ToArray())).ToArray();
    }
}
