using System.Collections.Immutable;

namespace WloEngine.Domain;

public record ItemOrigin(string Version, string Sha256, string? OriginalId);
public sealed record ItemTemplate : ContentDefinition
{
    public int Stack { get; init; } = 1;
    public string? Slot { get; init; }
    public string Owner { get; init; } = "不限";
    public string? Actor { get; init; }
    public int Minimum { get; init; } = 1;
    public string? ClassId { get; init; }
    public string? Form { get; init; }
    public string? Stat { get; init; }
    public int Bonus { get; init; }
    public ItemOrigin? Origin { get; init; }
    public override void Validate()
    {
        base.Validate();
        if (Id.Length > 100 || Slot?.Length > 50 || Kind != "item" || Stack < 1 || Minimum < 1 || Owner is not ("不限" or "主角" or "人寵")
           || Slot != null && (!Valid(Slot) || Stack != 1) || Slot == null && Stat != null
           || Bonus != 0 && string.IsNullOrWhiteSpace(Stat) || ExternalIds.Length != 0)
            throw new InvalidDataException("道具資格或堆疊設定錯誤，裝備必須單件。");
        if (Origin is { } o && (!Valid(o.Version) || o.Sha256 is not { Length: 64 } || !o.Sha256.All(Uri.IsHexDigit)
            || o.OriginalId != null && !Valid(o.OriginalId)))
            throw new InvalidDataException("來源版本、雜湊或原始 ID 錯誤。");
    }
    public static ItemTemplate Custom(string id, string name, string? slot = null) => new()
    {
        Kind = "item",
        Id = id,
        Code = id,
        Name = name,
        Description = "Custom",
        Enabled = true,
        Version = 1,
        Slot = slot
    };
}

public record ItemInstance(Guid Id, ItemTemplate Template, string Source, int Adjustment = 0);
public record Holding(ItemInstance Item, int Position, int Quantity);
public enum BagAction { 取得, 消耗, 拆分, 移動, 穿戴, 卸下, 全部卸下 }
public record BagCommand(Guid Request, BagAction Action, int From = 0, int To = 0, int Amount = 1,
    ItemTemplate? Template = null, string Source = "Custom");


public sealed partial class Inventory
{
    private sealed class NoSpace() : InvalidOperationException("背包已滿。");
    public ImmutableArray<Holding> Rows { get; private set; } = [];
    private ImmutableArray<Guid> requests = [];
    public IEnumerable<Holding> Worn() => Rows.Where(x => x.Position == -1);
    public Inventory Apply(BagCommand c, CharacterInstance actor, string form = "初始")
    {
        if (actor.Id != CharacterId) throw new InvalidDataException("背包持有人不符。");
        return Change(c, actor, form);
    }
    private Inventory Change(BagCommand c, CharacterInstance? actor, string form)
    {
        if (c.Request == Guid.Empty || requests.Contains(c.Request)) throw new InvalidDataException("請求重複或無效。");
        if (c.Amount < 1 || Capacity is < 1 or > 1000) throw new InvalidDataException("數量或容量無效。");
        var rows = Rows.ToList();
        var occupied = rows.Select(h => h.Position).ToHashSet();
        int cursor = 0;
        int Free()
        {
            while (cursor < Capacity) if (occupied.Add(cursor++)) return cursor - 1;
            throw new NoSpace();
        }
        void Target()
        {
            if (c.To < 0 || c.To >= Capacity || rows.Any(x => x.Position == c.To)) throw new InvalidDataException("目的格已占用或越界。");
        }
        void Replace(Holding old, Holding next) => rows[rows.IndexOf(old)] = next;
        if (c.Action == BagAction.取得)
        {
            var t = c.Template ?? throw new InvalidDataException("缺少模板。");
            t.Validate();
            if (!t.Enabled || string.IsNullOrWhiteSpace(c.Source)) throw new InvalidDataException("道具停用或缺少來源。");
            if (Rows.Where(h => h.Item.Template.Id == t.Id).Sum(h => (long)h.Quantity) + c.Amount > int.MaxValue)
                throw new InvalidDataException("同種道具數量溢位。");
            int left = c.Amount;
            foreach (var h in Rows.Where(h => h.Position >= 0 && h.Item.Template.Id == t.Id &&
                h.Item.Template.Version == t.Version && h.Item.Template.Stack == t.Stack && h.Item.Source == c.Source && h.Quantity < t.Stack))
            {
                int add = Math.Min(left, t.Stack - h.Quantity);
                Replace(h, h with { Quantity = h.Quantity + add });
                left -= add;
            }
            while (left > 0)
            {
                int n = Math.Min(left, t.Stack);
                var id = left == c.Amount ? c.Request : Guid.NewGuid();
                rows.Add(new(new(id, t, c.Source), Free(), n));
                left -= n;
            }
        }
        else if (c.Action is BagAction.全部卸下 or BagAction.卸下)
        {
            var worn = Worn().ToArray();
            if (c.Action == BagAction.卸下) worn = [worn.ElementAtOrDefault(c.From) ?? throw new InvalidDataException("查無裝備。")];
            foreach (var h in worn) Replace(h, h with { Position = Free() });
        }
        else
        {
            var h = rows.SingleOrDefault(x => x.Position == c.From && c.From >= 0) ?? throw new InvalidDataException("來源格無道具。");
            var t = h.Item.Template;
            switch (c.Action)
            {
                case BagAction.消耗:
                    if (t.Slot != null || h.Quantity < c.Amount) throw new InvalidDataException("該格數量不足或不可消耗。");
                    if (c.Amount == h.Quantity) rows.Remove(h); else Replace(h, h with { Quantity = h.Quantity - c.Amount });
                    break;
                case BagAction.拆分:
                    Target();
                    if (c.Amount >= h.Quantity) throw new InvalidDataException("拆分後須保留至少一件。");
                    Replace(h, h with { Quantity = h.Quantity - c.Amount });
                    rows.Add(new(h.Item with { Id = c.Request }, c.To, c.Amount));
                    break;
                case BagAction.移動:
                    var dest = rows.FirstOrDefault(x => x.Position == c.To && c.To >= 0);
                    if (dest == null) { Target(); Replace(h, h with { Position = c.To }); break; }
                    if (h == dest || dest.Item.Template.Id != t.Id || dest.Item.Template.Version != t.Version ||
                       dest.Item.Template.Stack != t.Stack || dest.Item.Source != h.Item.Source || h.Quantity > t.Stack - dest.Quantity)
                        throw new InvalidDataException("不可合併或超過堆疊上限。");
                    Replace(dest, dest with { Quantity = dest.Quantity + h.Quantity });
                    rows.Remove(h);
                    break;
                case BagAction.穿戴:
                    if (t.Slot == null || Worn().Any(x => x.Item.Template.Slot == t.Slot))
                        throw new InvalidDataException("不可穿戴或欄位已占用。");
                    if (actor == null || t.Owner != "不限" && t.Owner != (actor is PetInstance ? actor.Plan.Category == "HumanPet" ? "人寵" : "其他" : "主角") ||
                        t.Actor != null && t.Actor != actor.Plan.TemplateId || actor.Level < t.Minimum ||
                        t.ClassId != null && t.ClassId != actor.Plan.ClassId || t.Form != null && t.Form != form)
                        throw new InvalidDataException("角色、等級、職業或形態不符。");
                    Replace(h, h with { Position = -1 });
                    break;
                default: throw new InvalidDataException("不支援的操作。");
            }
        }
        return new Inventory(CharacterId, Capacity)
        {
            Rows = [.. rows],
            Version = checked(Version + 1),
            requests = actor == null ? requests : requests.Add(c.Request)
        };
    }

    public void Attach(StatContainer stats)
    {
        stats.ClearInventoryBonuses();
        foreach (var h in Worn())
        {
            var t = h.Item.Template;
            if (t.Stat != null) stats.AddBonus(t.Stat, "item." + h.Item.Id, BonusLayer.Equipment, (decimal)t.Bonus + h.Item.Adjustment);
        }
    }
}
