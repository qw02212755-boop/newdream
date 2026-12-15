namespace WloEngine.Domain;

public record GrowthDefaults(string Source, Dictionary<string, int> PointsPerLevel);

public abstract record GrowthDefinition : ContentDefinition
{
    public string SourceType { get; init; } = "Custom";

    public override void Validate()
    {
        base.Validate();
        var expected = this switch
        {
            PetTemplate => "pet", CharacterTemplate => "character", GrowthProfile => "growth",
            LevelCurve => "curve", _ => throw new InvalidDataException("未知成長資料。")
        };
        if (Kind != expected || SourceType != "Custom")
            throw new InvalidDataException("成長資料類型不符或未標記 Custom。");
    }
}

public record CharacterTemplate : GrowthDefinition
{
    public required string Category { get; init; }
    public required string ElementId { get; init; }
    public required int InitialLevel { get; init; }
    public required Dictionary<string, int> InitialStats { get; init; }
    public required string GrowthProfileId { get; init; }
    public required string LevelCurveId { get; init; }
    public string? ClassId { get; init; }
    public string? AppearanceId { get; init; }
    public string? PortraitId { get; init; }
    public string[]? SkillIds { get; init; }

    public override void Validate()
    {
        base.Validate();
        if (!Valid(Category) || !Valid(ElementId) || !Valid(GrowthProfileId) || !Valid(LevelCurveId)
            || InitialLevel < 1 || InitialStats is not { Count: > 0 } || InitialStats.Values.Any(n => n < 0)
            || SkillIds?.Any(x => !Valid(x)) == true)
            throw new InvalidDataException($"{Code} 的分類、初始值或引用無效。");
    }
}

public sealed record PetTemplate : CharacterTemplate
{
    public int InitialFriendship { get; init; }
    public int MaxFriendship { get; init; }
    public GrowthWeight? Weights { get; init; }
    public bool Rideable { get; init; }
    public bool Tradable { get; init; }
    public bool Equippable { get; init; }
    public bool CanChangeClass { get; init; }
    public bool CanRebirth { get; init; }
    public bool CanEvolve { get; init; }
    public required string Acquisition { get; init; }

    public override void Validate()
    {
        base.Validate();
        if (InitialFriendship < 0 || MaxFriendship < InitialFriendship || !Valid(Acquisition))
            throw new InvalidDataException("友好度或取得方式無效。");
        Weights?.Validate();
    }
}

public record GrowthWeight(Dictionary<string, int> Values)
{
    public void Validate()
    {
        if (Values == null || Values.Count > 64 || Values.Values.Any(n => n is < 0 or > 1000000))
            throw new InvalidDataException("成長權重須介於 0 至 1000000，最多 64 項。");
    }
}

public sealed record GrowthProfile : GrowthDefinition
{
    public required string Mode { get; init; }
    public required GrowthWeight Weights { get; init; }
    public int? PointsOverride { get; init; }
    public string? ClassId { get; init; }
    public int? RebirthStage { get; init; }

    public override void Validate()
    {
        base.Validate();
        if (Mode is not ("Manual" or "WeightedRandom" or "FixedRatio" or "Custom")
            || PointsOverride is < 0 or > 100 || RebirthStage < 0 || Weights == null)
            throw new InvalidDataException("配點模式、階段或點數無效，每級限 0 至 100 點。");
        Weights.Validate();
    }
}

public sealed record LevelCurve : GrowthDefinition
{
    public required int MaxLevel { get; init; }
    public long[]? Requirements { get; init; }
    public string? Expression { get; init; }

    public long[] Compile()
    {
        Validate();
        if (MaxLevel is < 1 or > 1000 || (Requirements == null) == (Expression == null))
            throw new InvalidDataException("最高等級限 1 至 1000，請擇一設定需求表或公式。");
        var result = Requirements?.ToArray() ?? new long[MaxLevel - 1];
        if (result.Length != MaxLevel - 1) throw new InvalidDataException("需求表長度須為最高等級減一。");
        if (Expression != null)
        {
            var formula = MathExpression.Parse(Expression);
            if (formula.Variables.Any(k => k != "LV")) throw new InvalidDataException("經驗公式僅支援 LV。");
            for (int i = 0; i < result.Length; i++)
            {
                var n = formula.Evaluate(_ => i + 1);
                if (n is not (>= 1 and <= 1000000000000) || !decimal.IsInteger(n.Value))
                    throw new InvalidDataException($"等級 {i + 1} 的經驗需求須為正整數且不超過一兆。");
                result[i] = (long)n;
            }
        }
        if (result.Any(x => x is < 1 or > 1000000000000))
            throw new InvalidDataException("經驗需求須為 1 至一兆。");
        return result;
    }
}
