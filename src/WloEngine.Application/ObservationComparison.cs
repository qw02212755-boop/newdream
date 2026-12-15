using WloEngine.Domain;

namespace WloEngine.Application;

public record ModelResult(string Sample, string Version, string ObservationType, string Code, long? Observed, decimal? Community, decimal? Hypothesis,
    Dictionary<string, decimal?> Custom, decimal? Active, string? Warning);

public class ObservationComparison(PcResearch pc, StatDefinition[] stats, FormulaDefinition[] formulas)
{
    readonly PcCalibration calibration = new(pc);

    public IEnumerable<ModelResult> Compare(Observation row)
    {
        var context = new Dictionary<string, decimal>();
        void Put(string key, long? value) { if (value.HasValue) context[key] = value.Value; }
        Put("LV", row.Number("Level"));
        Put("H", row.Number("SpringHP"));
        Put("CLASS", row.Number("Class"));
        if (long.TryParse(row.Stage, out var stage)) Put("REBIRTH_COUNT", stage);
        if (pc.Elements.TryGetValue(row["Element"], out var element)) context["ELEMENT"] = element["ELEMENT"];
        foreach (var key in PetGrowthAnalyzer.Codes)
            Put(key, row.Number((row.Kind == "PET" ? "Current" : "") + key));

        var container = new StatContainer(stats);
        string? warning = null;
        try
        {
            foreach (var k in PetGrowthAnalyzer.Codes.Where(context.ContainsKey)) container.SetBase(k, context[k]);
        }
        catch (InvalidDataException ex) { warning = ex.Message; }
        var invalid = warning != null;
        foreach (var code in PcCalibration.Codes)
        {
            warning = invalid ? warning : null;
            var stat = stats.FirstOrDefault(s => s.Code == code && s.Enabled);
            decimal? Compute(FormulaDefinition? preview)
            {
                if (stat == null || invalid || code == "SP") return null;
                try
                {
                    var engine = new FormulaEngine(stats, formulas, context, preview);
                    var id = preview?.Id ?? stat.FormulaId ?? engine.Binding(stat.Id);
                    return id == null ? null : engine.Calculate(id, k => context.ContainsKey(k) ? container.Get(k).BaseValue : null, _ => 0);
                }
                catch (Exception e) when (e is InvalidDataException or ArithmeticException) { warning = e.Message; return null; }
            }
            var custom = formulas.Where(f => f.SourceType == "Custom" && f.TargetStatId == stat?.Id).ToDictionary(f => f.Code, f => Compute(f));
            yield return new(row["SampleId"], row["GameVersion"], row["ObservationType"], code, row.Number(code),
                calibration.Predict(code == "HP" ? "TW03" : "TW01", code, row["Element"], context),
                calibration.Predict(PcCalibration.Sample, code, row["Element"], context), custom, Compute(null), warning);
        }
    }
}
