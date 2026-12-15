using System.Globalization;
using WloEngine.Domain;

namespace WloEngine.Application;

// 僅比對外部紀錄與既有研究試算，不依賴正式公式庫。
public sealed class PcCalibration(PcResearch pc)
{
    public const string Sample = "PC_RHODESTORY_SAMPLE_001";
    public const string Header = "SampleId,GameVersion,Level,Element,Class,Rebirth,STR,CON,INT,WIS,AGI,SpringHP,SpringSP,ObservedHP,ObservedSP,ObservedATK,ObservedMATK,ObservedDEF,ObservedMDEF,ObservedSPD,PredictedValue,Difference,Evidence,VerificationStatus,Stat,Source,Rounding";
    public static readonly IReadOnlyList<string> Codes = ["ATK", "DEF", "MATK", "MDEF", "SPD", "HP", "SP"];

    public record Group(string Input, decimal Factor, decimal Level, decimal Unknown, decimal Extra, string Element)
    {
        public decimal K(string element) => Level + (Element == element ? Extra : 0);
    }

    public static readonly IReadOnlyDictionary<string, Group> Groups = new Dictionary<string, Group>
    {
        ["ATK"] = new("STR", 2.0m, 1.4m, 1.0m, 0.6m, "火"),
        ["DEF"] = new("CON", 1.75m, 2.0m, 1.0m, 0.6m, "地"),
        ["MATK"] = new("INT", 2.0m, 1.4m, 1.0m, 0.2m, "火"),
        ["MDEF"] = new("WIS", 2.2m, 2.0m, 1.0m, 0.2m, "地"),
        ["SPD"] = new("AGI", 1.8m, 1.6m, 1.0m, 0.5m, "風")
    };

    // 依專案文件抄錄的等級係數，依序為 ATK、DEF、MATK、MDEF、SPD。
    private static readonly Dictionary<string, decimal[]> Community = new()
    {
        ["地"] = [1.4m, 2.6m, 1.4m, 2.2m, 1.6m],
        ["水"] = [1.4m, 2m, 1.4m, 2m, 1.6m],
        ["火"] = [2m, 2m, 1.6m, 2m, 1.6m],
        ["風"] = [1.4m, 2m, 1.4m, 2m, 2.1m]
    };

    // TW02 僅有風系等級係數，獨立保存以免 TW01 的修訂連帶改動。
    private static readonly decimal[] Wind2010 = [1.4m, 2m, 1.4m, 2m, 2.1m];

    private static readonly Dictionary<string, (string Input, decimal Factor)> CommunityFactors = new()
    {
        ["ATK"] = ("STR", 2m), ["DEF"] = ("CON", 1.75m), ["MATK"] = ("INT", 2m),
        ["MDEF"] = ("WIS", 2.2m), ["SPD"] = ("AGI", 1.8m)
    };

    public decimal? Coefficient(string source, string code, string element)
    {
        if (!Community.ContainsKey(element) || !Groups.TryGetValue(code, out var g)) return null;
        return source switch
        {
            Sample => g.K(element),
            "TW01" => Community[element][Codes.ToList().IndexOf(code)],
            "TW02" when element == "風" => Wind2010[Codes.ToList().IndexOf(code)],
            "WloEngine" when pc.Elements.TryGetValue(element, out var row)
                && row.TryGetValue(code + "_K", out var k) => k,
            _ => null
        };
    }

    public decimal? Predict(string source, string code, string element, IReadOnlyDictionary<string, decimal> inputs)
    {
        if (code == "SP") return null;
        if (source == "TW03" && code == "HP")
            return MathExpression.Parse("ROUND(180 + LV + (2 + 2 * LV ^ 0.35) * CON + H)")
                .Evaluate(key => inputs.TryGetValue(key, out var n) ? n : null);
        if (source == "WloEngine")
            return pc.Elements.ContainsKey(element) ? pc.Trial(code, element, inputs) : null;
        if (Coefficient(source, code, element) is not decimal k) return null;
        var (input, factor) = source == Sample
            ? (Groups[code].Input, Groups[code].Factor) : CommunityFactors[code];
        // TW02 僅代入風系 k，其他條件沿用 TW01，不加入職業倍率。
        return MathExpression.Parse("LV * K + STAT * A").Evaluate(key => key switch
        {
            "K" => k, "A" => factor,
            _ => inputs.TryGetValue(key == "STAT" ? input : key, out var n) ? n : null
        });
    }

    public string Status(string source, string code, string element)
    {
        if (!Community.ContainsKey(element) || !pc.Elements.ContainsKey(element)
            || !pc.Candidates.TryGetValue(code, out var expression) || string.IsNullOrWhiteSpace(expression))
            return "Unknown";
        if (code == "HP" && source is Sample or "TW03" or "WloEngine") return "PartialMatch";
        var comparison = source == "WloEngine" ? Sample : source;
        if (Coefficient(comparison, code, element) is not decimal k ||
            Coefficient("WloEngine", code, element) is not decimal candidate) return "Unknown";
        if (k != candidate) return "Conflict";

        // 用單位輸入確認候選式確實套用該係數。TW02 不提供獨立能力乘數。
        var group = Groups[code];
        var (input, factor) = comparison == Sample
            ? (group.Input, group.Factor) : CommunityFactors[code];
        decimal? Probe(int level, int points) => pc.Trial(code, element,
            new Dictionary<string, decimal> { ["LV"] = level, [input] = points });
        if (Probe(1, 0) is not decimal levelFactor) return "Unknown";
        if (levelFactor != k) return "Conflict";
        if (comparison == "TW02") return "CoefficientMatched";
        if (Probe(0, 1) is not decimal statFactor) return "Unknown";
        return statFactor == factor ? "CoefficientMatched" : "Conflict";
    }

    public static decimal? Round(decimal? value, string mode) => value is not decimal n ? null : mode switch
    {
        "Away" => decimal.Round(n, MidpointRounding.AwayFromZero),
        "Even" => decimal.Round(n, MidpointRounding.ToEven),
        "Floor" => decimal.Floor(n),
        "Ceil" => decimal.Ceiling(n),
        _ => n
    };

    private static string Cell(object? value)
    {
        if (value is decimal number) return number.ToString("G29", CultureInfo.InvariantCulture);
        if (value is not string text) return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        if (text.TrimStart() is [var first, ..] && "=+-@".Contains(first)) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    public string Csv(string source, string element, IReadOnlyDictionary<string, decimal> inputs,
        IReadOnlyDictionary<string, decimal?> observed, string mode, string sampleId, string version,
        decimal? springSp, string evidence)
    {
        decimal? Input(string key) => inputs.TryGetValue(key, out var n) ? n : null;
        var lines = new List<string> { Header };
        foreach (var code in Codes)
        {
            var prediction = Round(Predict(source, code, element, inputs), mode);
            decimal? Actual(string key) => observed.GetValueOrDefault(key);
            object?[] fields = [sampleId, version, Input("LV"), element, Input("CLASS"), Input("REBIRTH_COUNT"),
                Input("STR"), Input("CON"), Input("INT"), Input("WIS"), Input("AGI"), Input("H"), springSp,
                Actual("HP"), Actual("SP"), Actual("ATK"), Actual("MATK"), Actual("DEF"), Actual("MDEF"),
                Actual("SPD"), prediction, Actual(code) - prediction, evidence, Status(source, code, element),
                code, source, mode];
            lines.Add(string.Join(",", fields.Select(Cell)));
        }
        return string.Join("\r\n", lines) + "\r\n";
    }
}
