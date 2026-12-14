using System.Text.Json.Serialization;

namespace WloEngine.Domain;

public sealed record StatDefinition : ContentDefinition
{
    public required string Category { get; init; }
    public required string ValueType { get; init; }
    public required decimal MinValue { get; init; }
    public required decimal? MaxValue { get; init; }
    public required decimal? DefaultValue { get; init; }
    public required bool IsPercentage { get; init; }
    public required bool IsAllocatable { get; init; }
    public required int DisplayOrder { get; init; }
    public string? FormulaId { get; init; }
    public required string SourceType { get; init; }
    [JsonIgnore] public bool IsEnabled => Enabled;
    [JsonIgnore] public bool IsDerived => Category == "Derived";

    public override void Validate()
    {
        base.Validate();
        if (Kind != "stat" || !Valid(Category) || !Valid(SourceType)
            || FormulaId != null && !Valid(FormulaId))
            throw new InvalidDataException($"{Code} 的類別、來源或公式代碼無效。");
        if (ValueType is not ("Integer" or "Decimal" or "Percentage" or "Multiplier")
            || IsPercentage != (ValueType == "Percentage"))
            throw new InvalidDataException($"{Code} 的格式與百分比標記不符。");
        if (Category == "Extension" && SourceType != "Custom")
            throw new InvalidDataException("擴充能力的來源須為 Custom。");
        if (MinValue < 0 || MaxValue < MinValue || (IsAllocatable && (MaxValue is null || IsDerived))
            || Category == "Base" && MaxValue is null)
            throw new InvalidDataException($"{Code} 上下限或配點設定無效，基礎能力須設定上限。");
        if (IsDerived != (DefaultValue == null))
            throw new InvalidDataException("衍生能力的預設值須留空，其他能力須填寫預設值。");
        ValidateUnit(MinValue);
        if (MaxValue is decimal max) ValidateUnit(max);
        if (DefaultValue is decimal value) ValidateBase(value);
    }

    public void ValidateUnit(decimal value)
    {
        if (ValueType == "Integer" && decimal.Truncate(value) != value)
            throw new InvalidDataException($"{Code} 僅接受整數。");
    }

    public void ValidateBase(decimal value)
    {
        ValidateUnit(value);
        if (value < MinValue || value > MaxValue)
            throw new InvalidDataException($"{Code} 基礎值超出範圍（下限 {MinValue}，上限 {MaxValue?.ToString() ?? "不限"}）。");
    }
}
