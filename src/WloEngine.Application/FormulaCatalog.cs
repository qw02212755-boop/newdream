using System.Text.Json;
using WloEngine.Domain;

namespace WloEngine.Application;

public sealed partial class ContentCatalog
{
    public async Task<StatContainer> CreateContainerAsync(IReadOnlyDictionary<string, decimal> context)
    {
        var snapshot = await store.ReadAsync();
        var stats = snapshot.OfType<StatDefinition>().ToArray();
        return new StatContainer(stats, new FormulaEngine(stats, snapshot.OfType<FormulaDefinition>(), context));
    }

    public async Task<FormulaDefinition[]> FormulasAsync() =>
        (await store.ReadAsync()).OfType<FormulaDefinition>().OrderBy(f => f.Code, StringComparer.Ordinal).ToArray();

    public async Task<string> ExportFormulasAsync() => JsonSerializer.Serialize(
        (await FormulasAsync()).Select(f => f with { History = [] }), Format);

    public Task ImportFormulasAsync(string json)
    {
        FormulaDefinition[]? batch;
        try { batch = JsonSerializer.Deserialize<FormulaDefinition[]>(json, Format); }
        catch (JsonException e) { throw new InvalidDataException($"公式 JSON 錯誤：{e.Path}", e); }
        if (batch is not { Length: > 0 } || batch.Any(f => f is null || f.History is not { Length: 0 }))
            throw new InvalidDataException("請提供公式陣列，不可匯入歷史。");
        return WriteFormulas(batch, null);
    }

    public Task SaveFormulaAsync(FormulaDefinition item, bool create) => WriteFormulas([item], create);

    public async Task RestoreFormulaAsync(string id, int version, int expected)
    {
        var current = (await FormulasAsync()).SingleOrDefault(x => x.Id == id);
        var snapshot = current?.History.SingleOrDefault(x => x.Version == version)
            ?? throw new InvalidDataException("找不到指定版本。");
        await SaveFormulaAsync(snapshot with { Version = expected }, false);
    }

    private Task WriteFormulas(FormulaDefinition[] batch, bool? create) => store.UpdateAsync(current =>
    {
        var existing = current.OfType<FormulaDefinition>().ToDictionary(x => x.Id);
        var updates = new List<ContentDefinition>();
        var ids = new HashSet<string>();
        foreach (var f in batch)
        {
            f.Validate();
            if (!ids.Add(f.Id)) throw new InvalidDataException($"重複公式 ID：{f.Id}");
            if (!existing.TryGetValue(f.Id, out var old))
            {
                if (create == false) throw new InvalidDataException("找不到原公式。");
                updates.Add(f with { History = [], Version = create == true ? 1 : f.Version });
                continue;
            }
            if (create == true || old.Version != f.Version || old.Version == int.MaxValue)
                throw new InvalidDataException("公式 ID 重複或版本衝突，請重新載入。");
            if (old.Research != f.Research) throw new InvalidDataException("不可變更研究與正式區別。");
            var snapshot = old with { History = [] };
            if (JsonSerializer.Serialize(snapshot, Format) == JsonSerializer.Serialize(f with { History = [] }, Format))
                continue;
            updates.Add(f with { Version = old.Version + 1, History = [.. old.History, snapshot] });
        }
        return Validate(current, updates.ToArray());
    });

    private static void ValidateFormulas(IEnumerable<ContentDefinition> items)
    {
        var stats = items.OfType<StatDefinition>().ToArray();
        var rules = items.OfType<FormulaDefinition>().ToArray();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in rules)
        {
            if (!codes.Add(f.Code)) throw new InvalidDataException($"公式代碼重複：{f.Code}");
            if (!f.Enabled) _ = new FormulaEngine(stats, rules, preview: f);
        }
        var engine = new FormulaEngine(stats, rules);
        foreach (var stat in stats.Where(x => x.FormulaId != null))
            if (engine.Binding(stat.Id) != stat.FormulaId)
                throw new InvalidDataException($"能力 {stat.Code} 的公式 ID 未啟用或目標不符。");
    }
}
