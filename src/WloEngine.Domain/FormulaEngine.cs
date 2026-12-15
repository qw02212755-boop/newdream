namespace WloEngine.Domain;

public sealed class FormulaEngine : IStatFormula
{
    public static readonly IReadOnlyList<string> ContextNames =
        ["LV", "ELEMENT", "CLASS", "REBIRTH_COUNT"];
    private readonly Dictionary<string, StatDefinition> stats;
    private readonly Dictionary<string, FormulaDefinition> formulas;
    private readonly Dictionary<string, string> bindings = [];
    private readonly Dictionary<string, MathExpression> parsed = [];
    private readonly Dictionary<string, decimal> context;
    public Func<int>? LevelProvider { get; init; }
    private readonly Dictionary<string, HashSet<string>> dependencies = [];
    private readonly List<string> order = [];
    public IReadOnlyList<string> Order => order;

    public FormulaEngine(IEnumerable<StatDefinition> definitions, IEnumerable<FormulaDefinition> rules,
        IReadOnlyDictionary<string, decimal>? parameters = null, FormulaDefinition? preview = null)
    {
        context = new(parameters ?? new Dictionary<string, decimal>(), StringComparer.OrdinalIgnoreCase);
        stats = definitions.Where(x => x.Enabled).ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        formulas = rules.Where(f => f.Enabled && f.Id != preview?.Id && f.TargetStatId != preview?.TargetStatId)
            .ToDictionary(f => f.Id);
        if (preview != null) formulas.Add(preview.Id, preview);
        foreach (var f in formulas.Values)
        {
            f.Validate();
            if (!stats.Values.Any(s => s.Id == f.TargetStatId && s.IsDerived))
                throw new InvalidDataException($"找不到啟用的衍生能力 {f.TargetStatId}。");
            if (!bindings.TryAdd(f.TargetStatId, f.Id))
                throw new InvalidDataException($"目標 {f.TargetStatId} 已有啟用的公式。");
            parsed.Add(f.Id, MathExpression.Parse(f.Expression));
        }

        var heights = new Dictionary<string, int>();
        var visiting = new HashSet<string>();
        int Visit(string id, int depth)
        {
            if (depth > 24) throw new InvalidDataException("公式依賴超過 24 層。");
            if (heights.TryGetValue(id, out var known)) return known;
            if (!visiting.Add(id)) throw new InvalidDataException($"循環引用：{id}");
            var height = 1;
            dependencies[id] = [];
            var expression = parsed[id];
            foreach (var key in expression.Variables)
            {
                var (layer, name) = Split(key);
                if (layer == "CTX" && (ContextNames.Contains(name) || context.ContainsKey(name))) continue;
                if (!stats.TryGetValue(name, out var stat) || layer is not ("BASE" or "FINAL" or "DERIVED" or "")
                    || layer == "BASE" && stat.IsDerived || layer == "DERIVED" && !stat.IsDerived)
                    throw new InvalidDataException($"{id} 位置 {expression.Position(key)}：未知變數或層級錯誤 {key}");
                if (bindings.TryGetValue(stat.Id, out var dep))
                {
                    dependencies[id].Add(dep);
                    height = Math.Max(height, 1 + Visit(dep, depth + 1));
                }
            }
            if (height > 24) throw new InvalidDataException("公式依賴超過 24 層。");
            visiting.Remove(id);
            order.Add(id);
            return heights[id] = height;
        }
        foreach (var id in formulas.Keys.Order(StringComparer.Ordinal)) Visit(id, 1);
    }

    private (string Layer, string Name) Split(string key)
    {
        int dot = key.IndexOf('.');
        if (dot >= 0)
        {
            var name = key[(dot + 1)..];
            if (name.StartsWith('[')) name = name[1..^1].Replace("]]", "]");
            return (key[..dot], name);
        }
        return (ContextNames.Contains(key) || context.ContainsKey(key) ? "CTX" : "", key);
    }

    public IEnumerable<string> DependenciesOf(string id)
    {
        var selected = new HashSet<string> { id };
        foreach (var key in order.AsEnumerable().Reverse())
            if (selected.Contains(key)) selected.UnionWith(dependencies[key]);
        return order.Where(selected.Contains);
    }

    public string? Binding(string statId) => bindings.GetValueOrDefault(statId);

    public decimal? Evaluate(string id, Func<string, decimal?> readBase) => Evaluate(id, readBase, _ => 0);

    public decimal? Evaluate(string id, Func<string, decimal?> readBase, Func<string, decimal> bonus)
        => Calculate(id, readBase, bonus);

    public decimal? Calculate(string id, Func<string, decimal?> readBase, Func<string, decimal> bonus,
        Action<string>? trace = null)
    {
        var memo = new Dictionary<string, decimal?>();
        decimal? Resolve(string key)
        {
            var (layer, name) = Split(key);
            if (layer == "CTX" && name == "LV" && LevelProvider != null) return LevelProvider();
            if (layer == "CTX") return context.TryGetValue(name, out var n) ? n : null;
            var stat = stats[name];
            var value = stat.IsDerived ? Run(Binding(stat.Id)) : readBase(stat.Code);
            return layer == "FINAL" ? value + bonus(stat.Id) : value;
        }
        decimal? Run(string? key)
        {
            if (key == null || !parsed.TryGetValue(key, out var expr)) return null;
            if (memo.TryGetValue(key, out var result)) return result;
            if (memo.Count >= 256) throw new InvalidDataException("公式求值數量超限。");
            memo[key] = null;
            var value = formulas[key].Finish(expr.Evaluate(Resolve, trace));
            trace?.Invoke($"{key} → {value?.ToString() ?? "未知"}");
            return memo[key] = value;
        }
        return Run(id);
    }
}
