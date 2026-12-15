namespace WloEngine.Domain;

/// <summary>保留舊版同步用的堆疊摘要，實例明細另存於快照。</summary>
public sealed record ItemStack(string ItemId, int Quantity, int MaxStack);

/// <summary>背包快照，供持久化、重連同步與交易前後比對。</summary>
public sealed record InventorySnapshot(
    Guid CharacterId,
    int Capacity,
    long Version,
    ItemStack[] Stacks,
    Dictionary<string, string> Equipment, Holding[]? Details = null, Guid[]? Requests = null);

/// <summary>
/// 角色背包聚合根。所有增減都先完整驗證再套用，失敗時不改變原狀態；
/// Version 是應用程式管理的樂觀並行權杖，成功異動後遞增。
/// </summary>
public sealed partial class Inventory
{
    public Guid CharacterId { get; }
    public int Capacity { get; }
    public long Version { get; private set; }
    public IReadOnlyList<ItemStack> Stacks => Rows.Where(h => h.Position >= 0)
        .Select(h => new ItemStack(h.Item.Template.Id, h.Quantity, h.Item.Template.Stack)).ToArray();
    public IReadOnlyDictionary<string, string> Equipment => Worn().ToDictionary(h => h.Item.Template.Slot!, h => h.Item.Template.Id);
    public int FreeSlots => Capacity - Stacks.Count;

    public Inventory(Guid characterId, int capacity)
    {
        if (characterId == Guid.Empty || capacity is < 1 or > 1000) throw new InvalidDataException("背包持有人或容量錯誤。");
        CharacterId = characterId;
        Capacity = capacity;
    }
    private void Commit(Inventory next)
    {
        Rows = next.Rows;
        Version = next.Version;
        requests = next.requests;
    }
    public int Count(string itemId)
    {
        ValidateItemId(itemId);
        return Stacks.Where(x => x.ItemId == itemId).Sum(x => x.Quantity);
    }
    public bool TryAdd(string itemId, int quantity, int maxStack)
    {
        ValidateItemId(itemId);
        var template = ItemTemplate.Custom(itemId, itemId) with { Stack = maxStack };
        try
        {
            Commit(Change(new(Guid.NewGuid(), BagAction.取得, Amount: quantity, Template: template, Source: "舊版"), null, ""));
            return true;
        }
        catch (NoSpace) { return false; }
    }
    public void Add(string itemId, int quantity, int maxStack)
    {
        if (!TryAdd(itemId, quantity, maxStack)) throw new NoSpace();
    }
    public bool TryRemove(string itemId, int quantity)
    {
        ValidateItemId(itemId);
        if (quantity <= 0) throw new InvalidDataException("消耗數量須為正整數。");
        var next = this;
        foreach (var row in Rows.Reverse().Where(x => x.Position >= 0 && x.Item.Template.Id == itemId && x.Item.Template.Slot == null))
        {
            int n = Math.Min(quantity, row.Quantity);
            next = next.Change(new(Guid.NewGuid(), BagAction.消耗, row.Position, Amount: n), null, "");
            quantity -= n;
            if (quantity == 0) { Commit(next); return true; }
        }
        return false;
    }
    public void Remove(string itemId, int quantity)
    {
        if (!TryRemove(itemId, quantity)) throw new InvalidOperationException("物品數量不足。");
    }
    // 舊介面僅接受舊式單件，不能繞過新版模板資格。
    public void Equip(string slot, string itemId)
    {
        ValidateSlot(slot);
        ValidateItemId(itemId);
        var h = Rows.FirstOrDefault(x => x.Position >= 0 && x.Item.Source == "舊版" && x.Item.Template.Id == itemId && x.Item.Template.Stack == 1);
        if (h == null || Equipment.ContainsKey(slot)) throw new InvalidOperationException("無可用舊裝備或欄位已占用。");
        long version = checked(Version + 1);
        Rows = Rows.Replace(h, h with { Position = -1, Item = h.Item with { Template = h.Item.Template with { Slot = slot } } });
        Version = version;
    }
    public void Unequip(string slot, int maxStack = 1)
    {
        ValidateSlot(slot);
        int index = Worn().ToList().FindIndex(x => x.Item.Template.Slot == slot);
        if (index < 0) throw new InvalidOperationException("裝備欄位是空的。");
        try { Commit(Change(new(Guid.NewGuid(), BagAction.卸下, index), null, "")); }
        catch (NoSpace) { throw new InvalidOperationException("背包已滿。"); }
    }
    public InventorySnapshot Snapshot() => new(CharacterId, Capacity, Version, Stacks.ToArray(), new(Equipment), Rows.ToArray(), requests.ToArray());
    public static Inventory FromSnapshot(InventorySnapshot snapshot)
    {
        var bag = new Inventory(snapshot.CharacterId, snapshot.Capacity);
        if (snapshot.Details is { } details)
        {
            bag.Rows = [.. details];
            bag.requests = [.. snapshot.Requests ?? []];
            foreach (var h in details)
            {
                h.Item.Template.Validate();
                if (h.Quantity < 1 || h.Quantity > h.Item.Template.Stack || h.Position < -1 || h.Position >= bag.Capacity ||
                    h.Position == -1 && h.Item.Template.Slot == null) throw new InvalidDataException("無效背包內容。");
            }
            if (details.Select(x => x.Item.Id).Distinct().Count() != details.Length ||
                details.Where(x => x.Position >= 0).Select(x => x.Position).Distinct().Count() != bag.Stacks.Count ||
                !bag.Stacks.SequenceEqual(snapshot.Stacks) || !bag.Equipment.OrderBy(x => x.Key).SequenceEqual(snapshot.Equipment.OrderBy(x => x.Key)))
                throw new InvalidDataException("背包快照不一致。");
        }
        else
        {
            foreach (var x in snapshot.Stacks)
            {
                if (x.Quantity < 1 || x.Quantity > x.MaxStack || bag.FreeSlots == 0) throw new InvalidDataException("無效堆疊。");
                bag.Rows = bag.Rows.Add(new(new(Guid.NewGuid(), ItemTemplate.Custom(x.ItemId, x.ItemId) with { Stack = x.MaxStack }, "舊版"), bag.Rows.Length, x.Quantity));
            }
            foreach (var (slot, id) in snapshot.Equipment)
            {
                ValidateSlot(slot);
                ValidateItemId(id);
                bag.Rows = bag.Rows.Add(new(new(Guid.NewGuid(), ItemTemplate.Custom(id, id, slot), "舊版"), -1, 1));
            }
        }
        bag.Version = snapshot.Version;
        return bag;
    }
    private static void ValidateItemId(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId) || itemId != itemId.Trim() || itemId.Length > 100)
            throw new InvalidDataException("物品識別碼無效。");
    }

    private static void ValidateSlot(string slot)
    {
        if (string.IsNullOrWhiteSpace(slot) || slot != slot.Trim() || slot.Length > 50)
            throw new InvalidDataException("裝備欄位無效。");
    }
}
