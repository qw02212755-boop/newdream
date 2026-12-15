using WloEngine.Domain;
using System.Text.Json;
namespace WloEngine.Application;

public sealed partial class ContentCatalog
{
    public async Task<SkillTemplate[]> SkillsAsync() => (await store.ReadAsync()).OfType<SkillTemplate>().ToArray();
    public Task SaveSkillAsync(SkillTemplate input, int? expected) => store.UpdateAsync(all =>
    {
        var old = all.SingleOrDefault(x => x.Id == input.Id) as SkillTemplate;
        if (old?.Version != expected || expected == int.MaxValue) throw new InvalidDataException("技能版本衝突。");
        var updated = input with { Version = (expected ?? 0) + 1, History = old == null ? [] : [.. old.History, old with { History = [] }] };
        updated.Validate();
        var skills = all.OfType<SkillTemplate>().ToArray();
        if (skills.Any(x => x.Id != input.Id && x.Code == input.Code)) throw new InvalidDataException("技能代碼重複。");
        var previous = skills.SelectMany(s => s.History.Append(s)).ToArray();
        if (input.Origin is { OriginalId: not null } origin && previous.Any(s => s.Id != input.Id && s.Origin is { } other && other.Version == origin.Version &&
            other.Sha256.Equals(origin.Sha256, StringComparison.OrdinalIgnoreCase) && other.OriginalId == origin.OriginalId))
            throw new InvalidDataException("技能來源對照重複。");
        var versions = previous.Append(updated);
        foreach (var group in versions.SelectMany(s => s.Effects).Select(x => x.Formula).OfType<FormulaDefinition>().GroupBy(f => (f.Id, f.Version)))
            if (group.Select(f => JsonSerializer.Serialize(f)).Distinct().Count() > 1)
                throw new InvalidDataException("同一公式版本不可改寫，請提升公式版本。");
        return Validate(all, [updated]);
    });

    public async Task<SkillScene> Scenario(CharacterInstance caster, SkillRank selected, int seed, int hp, int sp, TimedEffect[] initial, SkillUnit[] targets)
    {
        var rank = caster.AvailableSkills().FirstOrDefault(x => x.Template.Id == selected.Template.Id && x.Template.Version == selected.Template.Version && x.Level >= selected.Level)
            ?? throw new InvalidDataException("尚未習得或裝備已卸下。");
        selected = rank with { Level = selected.Level };
        selected.Validate();
        selected.Template.Require(caster);
        var stats = await StatsAsync();
        var plan = caster.Plan;
        var source = new SkillUnit(new(caster.Id.ToString(), plan.Name, BattleSide.Ally, caster.Level, 100, hp, 0, 0, 0, plan.ElementId),
            sp, 100, plan.Codes.Select((code, i) => (code, i)).ToDictionary(x => x.code, x => (decimal)caster.Value(x.i)), [.. initial], caster.Bag.Snapshot());
        if (targets.Length > 8) throw new InvalidDataException("試算場景最多八個額外單位。");
        SkillUnit[] units = [source, .. targets];
        if (units.Select(u => u.Unit.Id).Distinct().Count() != units.Length) throw new InvalidDataException("場景單位識別碼重複。");
        foreach (var u in units) u.Values(stats);
        return new(Guid.NewGuid(), 0, 1, seed, selected, stats, units);
    }
}
