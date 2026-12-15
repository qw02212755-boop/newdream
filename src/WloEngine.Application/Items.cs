using WloEngine.Domain;
namespace WloEngine.Application;

public sealed partial class ContentCatalog
{
    public async Task<ItemTemplate[]> ItemsAsync() => (await store.ReadAsync()).OfType<ItemTemplate>().ToArray();
    public Task SaveItemAsync(ItemTemplate input, int? expected) => store.UpdateAsync(all =>
    {
        var old = all.SingleOrDefault(x => x.Id == input.Id);
        if (old?.Version != expected || expected == int.MaxValue) throw new InvalidDataException("模板版本衝突。");
        var item = input with { Version = (expected ?? 0) + 1 };
        item.Validate();
        if (item.GrantedSkill is { } grant)
        {
            var template = all.OfType<SkillTemplate>().SelectMany(s => s.History.Append(s))
                .SingleOrDefault(s => s.Id == grant.Template.Id && s.Version == grant.Template.Version);
            if (template == null || !template.Enabled) throw new InvalidDataException("找不到可用的授予技能版本。");
            item = item with { GrantedSkill = new(template with { History = [] }, grant.Level) };
            item.Validate();
        }
        if (item.Stat != null)
        {
            var stat = all.OfType<StatDefinition>().FirstOrDefault(x => x.Enabled && x.Code == item.Stat)
                ?? throw new InvalidDataException("找不到可用能力。");
            stat.ValidateUnit(item.Bonus);
        }
        foreach (var other in all.OfType<ItemTemplate>().Where(t => t.Id != item.Id))
        {
            if (other.Code == item.Code) throw new InvalidDataException("代碼重複。");
            if (item.Origin is { OriginalId: not null } a && other.Origin is { } b &&
               a.Version == b.Version && a.OriginalId == b.OriginalId && a.Sha256.Equals(b.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("來源對照重複。");
        }
        return Validate(all, [item]);
    });
}
