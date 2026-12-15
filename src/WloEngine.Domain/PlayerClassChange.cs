using System.Text.Json;

namespace WloEngine.Domain;

public record ClassSeries(string Id, string Name, string Affinity);
public record ClassDefinition(string Id, string Code, string Name, string SeriesId, string BonusStatCode,
    decimal Percent, string CloakId, string SkillId, string SkillName, string? PassiveEffectId = null,
    string? CloakEffectId = null, string? CloakStat = null)
{
    public decimal? Bonus(string code, decimal? intrinsic) => code == BonusStatCode ? intrinsic * Percent / 100m : 0m;
}

public record EntryRules(int Minimum = 100, int Maximum = 199, int Offset = 99,
    string Trial = "入職考驗", string Officer = "入職神官", string StatSource = "Base",
    string SkillQuest = "皇帝的陵寢");

public record ClassCatalog(int Version, EntryRules Rules, ClassSeries[] Series, ClassDefinition[] Classes)
{
    public void Validate()
    {
        static bool Empty(string? s) => string.IsNullOrWhiteSpace(s) || s != s.Trim() || s.Length > 100;
        if (Rules.Minimum <= Rules.Offset || Rules.Offset < 0 || Rules.Maximum < Rules.Minimum ||
            Rules.Maximum > 1000 || Empty(Rules.Trial) || Empty(Rules.Officer) || Empty(Rules.SkillQuest) ||
            Rules.StatSource is not ("Base" or "Final"))
            throw new InvalidDataException("入職門檻、能力來源或任務設定無效。");
        if (Series.Length == 0 || Series.Select(s => s.Id).Distinct().Count() != Series.Length ||
            Series.Any(s => Empty(s.Id) || Empty(s.Name) || s.Affinity is not ("STR" or "INT")))
            throw new InvalidDataException("系列代碼重複或資格設定錯誤。");
        if (Classes.Length == 0 || Classes.Select(x => x.Id).Distinct().Count() != Classes.Length ||
            Classes.Select(x => x.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Classes.Length ||
            Classes.Any(x => new[] { x.Id, x.Code, x.Name, x.BonusStatCode, x.CloakId, x.SkillId, x.SkillName }.Any(Empty)
                || !Series.Any(s => s.Id == x.SeriesId) || x.Percent is < 0 or > 1000))
            throw new InvalidDataException("職業識別重複、欄位缺漏、系列或百分點無效。");
    }
}

public record CloakReward(string CloakId, string OriginalClassId, string CurrentClassId,
    int OriginalTransitionLevel, string? BonusStatCode, decimal? BonusValue, string? SpecialEffectId, bool Claimed);
public record EntryRecord(Guid RequestId, int CatalogVersion, int PreviousLevel, int NewLevel,
    ClassDefinition Class, CloakReward Cloak, string SkillQuest, DateTimeOffset At)
{
    public string? QualifiedSkill(bool questCompleted) => questCompleted ? Class.SkillId : null;
}
public record EntryConditions(bool TrialCompleted, string Officer, int FreeSlots, int Equipped,
    decimal? FinalStrength = null, decimal? FinalIntelligence = null);
public interface IClassMirror { Task SwitchAsync(Guid player, string targetClass, int revision, Guid requestId); }
public interface ILevelPolicy { int Resolve(CharacterInstance player, string purpose); }
public class DisplayLevelPolicy : ILevelPolicy
{
    public int Resolve(CharacterInstance player, string purpose) => player.DisplayLevel;
}

public static class PlayerClassChange
{
    public static string[] Eligible(ClassCatalog catalog, decimal str, decimal intelligence) =>
        catalog.Series.Where(s => str == intelligence || s.Affinity == (str > intelligence ? "STR" : "INT")).Select(s => s.Id).ToArray();

    // 永遠在副本執行。只有持有交易的儲存服務可以寫入入職結果。
    public static CharacterInstance Preview(CharacterInstance player, ClassCatalog catalog,
        string target, EntryConditions conditions, Guid requestId)
    {
        catalog.Validate();
        var rules = catalog.Rules;
        if (player is PetInstance || player.Plan.Friendship != null) throw new InvalidOperationException("夥伴不可使用主角入職。");
        if (player.ClassChangeCount != 0) throw new InvalidOperationException("已入職，不得重複領獎。");
        if (requestId == Guid.Empty) throw new InvalidOperationException("缺少請求識別碼。");
        if (player.Level < rules.Minimum || player.Level > rules.Maximum)
            throw new InvalidOperationException($"入職等級須為 {rules.Minimum} 至 {rules.Maximum}。");
        if (!conditions.TrialCompleted) throw new InvalidOperationException($"尚未完成{rules.Trial}。");
        if (conditions.Officer != rules.Officer) throw new InvalidOperationException($"請由{rules.Officer}執行。");
        if (conditions.Equipped < 0 || conditions.FreeSlots <= conditions.Equipped)
            throw new InvalidOperationException("背包空間不足，需容納卸下裝備與一件披風。");
        var job = catalog.Classes.SingleOrDefault(c => c.Id == target) ?? throw new InvalidOperationException("未知職業。");
        decimal Read(string code, decimal? final)
        {
            if (rules.StatSource == "Final") return final ?? throw new InvalidOperationException("缺少可信的加成後能力。");
            var index = player.Plan.Codes.IndexOf(code);
            return index < 0 ? throw new InvalidOperationException("缺少基礎能力。") : player.Value(index);
        }
        if (!Eligible(catalog, Read("STR", conditions.FinalStrength), Read("INT", conditions.FinalIntelligence)).Contains(job.SeriesId))
            throw new InvalidOperationException("力量與智力不符合職業系列。");
        var copy = JsonSerializer.Deserialize<CharacterInstance>(JsonSerializer.Serialize(player))!;
        var cloak = new CloakReward(job.CloakId, job.Id, job.Id, player.Level, job.CloakStat, null, job.CloakEffectId, true);
        copy.Enter(new(requestId, catalog.Version, player.Level, player.Level - rules.Offset, job, cloak, rules.SkillQuest, DateTimeOffset.UtcNow));
        return copy;
    }
}
