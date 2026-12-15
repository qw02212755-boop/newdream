using WloEngine.Domain;

namespace WloEngine.Application;

public record PcResearch(Dictionary<string, Dictionary<string, decimal>> Elements,
    Dictionary<string, string> Candidates)
{
    public decimal? Trial(string code, string element, IReadOnlyDictionary<string, decimal> inputs,
        Action<string>? trace = null)
    {
        if (!Candidates.TryGetValue(code, out var expression)) return null;
        var coefficients = Elements[element];
        return MathExpression.Parse(expression).Evaluate(key =>
            coefficients.TryGetValue(key, out var k) ? k :
            inputs.TryGetValue(key, out var n) ? n : null, trace);
    }
}
