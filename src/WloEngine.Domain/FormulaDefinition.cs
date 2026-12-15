namespace WloEngine.Domain;

public sealed record FormulaDefinition : ContentDefinition
{
    public required string Expression { get; init; }
    public required string Category { get; init; }
    public required string TargetStatId { get; init; }
    public required string SourceType { get; init; }
    public required string VerificationStatus { get; init; }
    public string RoundingMode { get; init; } = "None";
    public decimal? MinValue { get; init; }
    public decimal? MaxValue { get; init; }
    public bool Research { get; init; }
    public FormulaDefinition[] History { get; init; } = [];

    public override void Validate()
    {
        base.Validate();
        if (Kind != "formula" || !Valid(Category) || !Valid(TargetStatId) || !Valid(SourceType)
            || !Valid(VerificationStatus) || MinValue > MaxValue ||
            RoundingMode is not ("None" or "Round" or "Floor" or "Ceil"))
            throw new InvalidDataException($"{Code} 的分類、來源、目標、取整或範圍無效。");
        if (Enabled && (Research || SourceType != "Custom" || VerificationStatus != "Approved"))
            throw new InvalidDataException("只可啟用已核准的自訂正式公式。");
    }

    public decimal? Finish(decimal? value)
    {
        if (value is not decimal n) return null;
        var rounded = RoundingMode switch
        {
            "Round" => decimal.Round(n, MidpointRounding.AwayFromZero),
            "Floor" => decimal.Floor(n), "Ceil" => decimal.Ceiling(n), _ => n
        };
        return Math.Clamp(rounded, MinValue ?? decimal.MinValue, MaxValue ?? decimal.MaxValue);
    }
}
