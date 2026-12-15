namespace WloEngine.Domain;

public interface IStatFormula
{
    decimal? Evaluate(string formulaId, Func<string, decimal?> readBase);
    decimal? Evaluate(string id, Func<string, decimal?> readBase, Func<string, decimal> bonus) => Evaluate(id, readBase);
    string? Binding(string statId) => null;
}

public interface IStatEffect
{
    decimal Apply(StatDefinition stat, StatValues values, decimal fixedTotal);
}

public enum BonusLayer { Equipment, Passive, Status, Other }

public record StatValues(decimal? BaseValue, decimal EquipmentBonus, decimal PassiveBonus,
    decimal StatusBonus, decimal OtherBonus)
{
    public decimal? ClassBonus { get; init; } = 0;
    public decimal? FinalValue => BaseValue + ClassBonus + EquipmentBonus + PassiveBonus + StatusBonus + OtherBonus;
}

public sealed class StatContainer
{
    private readonly Dictionary<string, StatDefinition> definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, decimal> bases = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Id, string Source), (BonusLayer Layer, decimal Amount)> bonuses = [];
    public Func<Inventory>? InventoryProvider { get; init; }
    private Inventory? appliedBag;
    private long appliedVersion;
    public Func<string, decimal?>? BaseProvider { get; init; }
    public ClassDefinition? CurrentClass { get; set; }
    private readonly IStatFormula? formulas;

    public StatContainer(IEnumerable<StatDefinition> stats, IStatFormula? formulas = null)
    {
        this.formulas = formulas;
        foreach (var stat in stats.Where(x => x.IsEnabled))
        {
            stat.Validate();
            definitions.Add(stat.Code, stat);
            if (stat.DefaultValue is decimal value) bases.Add(stat.Code, value);
        }
    }

    private StatDefinition Find(string code) => definitions.TryGetValue(code, out var stat)
        ? stat : throw new KeyNotFoundException($"未知或停用的能力「{code}」。");

    public void SetBase(string code, decimal value)
    {
        var stat = Find(code);
        if (stat.IsDerived) throw new InvalidDataException("衍生能力須由公式計算。");
        stat.ValidateBase(value);
        bases[code] = value;
    }

    public bool AddBonus(string code, string source, BonusLayer layer, decimal amount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (!Enum.IsDefined(layer)) throw new ArgumentOutOfRangeException(nameof(layer));
        var stat = Find(code);
        stat.ValidateUnit(amount);
        return bonuses.TryAdd((stat.Id, source.Trim()), (layer, amount));
    }

    public bool RemoveBonus(string code, string source) => bonuses.Remove((Find(code).Id, source.Trim()));

    internal void ClearInventoryBonuses()
    {
        foreach (var key in bonuses.Keys.Where(k => k.Source.StartsWith("item.", StringComparison.Ordinal)
            && bonuses[k].Layer == BonusLayer.Equipment).ToArray())
            bonuses.Remove(key);
    }

    public int RemoveSource(string source)
    {
        var keys = bonuses.Keys.Where(k => k.Source == source.Trim()).ToArray();
        foreach (var key in keys) bonuses.Remove(key);
        return keys.Length;
    }

    public decimal? Evaluate(string code, IStatEffect? effect = null)
    {
        var values = Get(code);
        if (values.FinalValue is not decimal total) return null;
        return effect?.Apply(Find(code), values, total) ?? total;
    }

    public StatValues Get(string code)
    {
        if (InventoryProvider?.Invoke() is { } bag && (bag != appliedBag || bag.Version != appliedVersion))
        {
            bag.Attach(this);
            appliedBag = bag;
            appliedVersion = bag.Version;
        }
        var stat = Find(code);
        decimal? ReadBase(string key) => BaseProvider?.Invoke(key) ?? (bases.TryGetValue(key, out var value) ? value : null);
        var value = stat.IsDerived && (stat.FormulaId ?? formulas?.Binding(stat.Id)) is string id
            ? formulas?.Evaluate(id, ReadBase, key => bonuses.Where(x => x.Key.Id == key).Sum(x => x.Value.Amount)) : ReadBase(code);
        decimal Sum(BonusLayer layer) => bonuses
            .Where(x => x.Key.Id == stat.Id && x.Value.Layer == layer).Sum(x => x.Value.Amount);
        decimal? classBonus = 0;
        if (CurrentClass is { } job && job.BonusStatCode == stat.Code)
        {
            // 再算裸裝值，避免 FINAL.STR 等間接引用把裝備納入倍率。
            var intrinsic = stat.IsDerived && (stat.FormulaId ?? formulas?.Binding(stat.Id)) is string binding
                ? formulas?.Evaluate(binding, ReadBase, _ => 0) : ReadBase(code);
            classBonus = job.Bonus(code: stat.Code, intrinsic);
        }
        return new(value, Sum(BonusLayer.Equipment), Sum(BonusLayer.Passive),
            Sum(BonusLayer.Status), Sum(BonusLayer.Other)) { ClassBonus = classBonus };
    }
}
