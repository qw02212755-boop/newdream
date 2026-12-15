using System.Collections.Immutable;

namespace WloEngine.Domain;

public record SkillEffect(string Kind, FormulaDefinition? Formula = null, string? Key = null, int Turns = 0);
public record SkillRank(SkillTemplate Template, int Level)
{
    public void Validate()
    {
        Template.Validate();
        if (!Template.Enabled || Level < 1 || Level > Template.MaxRank) throw new InvalidDataException("技能停用或技能等級越界。");
    }
}

public sealed record SkillTemplate : ContentDefinition
{
    public required int MaxRank { get; init; }
    public required int MinimumLevel { get; init; }
    public string? ClassId { get; init; }
    public required int Cost { get; init; }
    public required string Camp { get; init; }
    public required int Limit { get; init; }
    public required string Life { get; init; }
    public required bool AllowSelf { get; init; }
    public required ImmutableArray<SkillEffect> Effects { get; init; }
    public ItemOrigin? Origin { get; init; }
    public string SourceType { get; init; } = "Custom";
    public string VerificationStatus { get; init; } = "Synthetic";
    public ImmutableArray<SkillTemplate> History { get; init; } = [];
    public void Require(CharacterInstance a)
    {
        if (a.Level < MinimumLevel || ClassId != null && a.Plan.ClassId != ClassId)
            throw new InvalidDataException("等級或職業不符。");
    }

    public static readonly ImmutableArray<string> Attributes = ["STR", "CON", "INT", "WIS", "AGI"];
    public override void Validate()
    {
        base.Validate();
        if (Kind != "skill" || SourceType != "Custom" || VerificationStatus != "Synthetic" || ExternalIds.Length != 0 ||
            MaxRank is < 1 or > 100 || MinimumLevel < 1 || Cost < 0 || Camp is not ("友方" or "敵方" or "任意") ||
            Life is not ("存活" or "死亡" or "任意") || Limit is < 1 or > 8 || Effects.IsDefaultOrEmpty || Effects.Length > 16)
            throw new InvalidDataException("技能來源、等級、目標或效果設定錯誤。");
        ValidateOrigin(Origin);
        foreach (var e in Effects)
        {
            if (e == null) throw new InvalidDataException("缺少效果。");
            if (e.Kind is not ("傷害" or "治療" or "恢復" or "加成" or "附加" or "移除"))
                throw new InvalidDataException("不支援的效果。");
            if (e.Kind is "附加" or "移除" or "加成" && !Valid(e.Key!)) throw new InvalidDataException("缺少狀態或能力代碼。");
            if (e.Kind == "加成" && !Attributes.Contains(e.Key!)) throw new InvalidDataException("不支援的能力。");
            if (e.Kind is "附加" or "加成" ? e.Turns is < 1 or > 100 : e.Turns != 0)
                throw new InvalidDataException("持續回合無效。");
            if (e.Kind is "附加" or "移除")
            {
                if (e.Formula != null) throw new InvalidDataException("狀態操作不可附加數值公式。");
                continue;
            }
            var f = e.Formula ?? throw new InvalidDataException("缺少數值公式。");
            f.Validate();
            if (f.Research || f.SourceType != "Custom" || f.VerificationStatus != "Synthetic" || f.History.Length != 0 ||
                f.MinValue is null or < 0 || f.MaxValue is null or > 1000000 || f.RoundingMode == "None" ||
                decimal.Truncate(f.MinValue.Value) != f.MinValue || decimal.Truncate(f.MaxValue.Value) != f.MaxValue)
                throw new InvalidDataException("僅接受有整數上下界與取整方式的自訂試算公式。");
            foreach (var v in MathExpression.Parse(f.Expression).Variables)
                if (v is not ("LV" or "RANK" or "HP" or "SP" or "TARGET_HP" or "TARGET_SP" or "ROLL") &&
                    !Attributes.Contains(v) && !Attributes.Any(k => v == "TARGET_" + k))
                    throw new InvalidDataException($"未允許變數 {v}。");
        }
    }

    public static SkillTemplate[] Samples()
    {
        SkillEffect Numeric(string kind, string expr, string? key = null, int turns = 0) => new(kind, new FormulaDefinition
        {
            Id = "custom." + kind,
            Code = kind,
            Kind = "formula",
            Name = kind,
            Description = "試算",
            Version = 1,
            Enabled = false,
            Category = "技能",
            TargetStatId = key ?? kind,
            Expression = expr,
            SourceType = "Custom",
            VerificationStatus = "Synthetic",
            MinValue = 0,
            MaxValue = 1000000,
            RoundingMode = "Floor"
        }, key, turns);
        SkillTemplate Make(string code, string name, string side, params SkillEffect[] effects) => new()
        {
            Id = "skill." + code,
            Code = code,
            Kind = "skill",
            Name = name,
            Description = "自訂效果測例",
            Version = 1,
            Enabled = true,
            MaxRank = 5,
            MinimumLevel = 1,
            Cost = 3,
            Camp = side,
            Limit = 1,
            Life = "存活",
            AllowSelf = side == "友方",
            Effects = [.. effects]
        };
        return [
            Make("hit","試驗打擊","敵方",Numeric("傷害","STR + 5 * RANK + FLOOR(ROLL * 3)"),new("附加",null,"標記",2)),
            Make("care","試驗回復","友方",Numeric("治療","10 * RANK"),Numeric("恢復","2"),new("移除",null,"標記")),
            Make("focus","試驗專注","友方",Numeric("加成","5 * RANK","STR",2))];
    }
}
