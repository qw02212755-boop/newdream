namespace WloEngine.Domain;

/// <summary>背包中的一格物品。定義資料與實例分離，實例只保存數量與堆疊上限快照。</summary>
public sealed record ItemStack(string ItemId, int Quantity, int MaxStack);

/// <summary>背包快照，供持久化、重連同步與交易前後比對。</summary>
public sealed record InventorySnapshot(
    Guid CharacterId,
    int Capacity,
    long Version,
    ItemStack[] Stacks,
    Dictionary<string, string> Equipment);

/// <summary>
/// 角色背包聚合根。所有增減都先完整驗證再套用，失敗時不改變原狀態；
/// Version 是應用程式管理的樂觀並行權杖，成功異動後遞增。
/// </summary>
public sealed class Inventory
{
    private readonly List<ItemStack> _stacks = [];
    private readonly Dictionary<string, string> _equipment = new(StringComparer.Ordinal);

    public Guid CharacterId { get; }
    public int Capacity { get; }
    public long Version { get; private set; }
    public IReadOnlyList<ItemStack> Stacks => _stacks.AsReadOnly();
    public IReadOnlyDictionary<string, string> Equipment => _equipment;
    public int FreeSlots => Capacity - _stacks.Count;

    public Inventory(Guid characterId, int capacity)
    {
        if (characterId == Guid.Empty) throw new InvalidDataException("缺少角色識別碼。");
        if (capacity is < 1 or > 1000) throw new InvalidDataException("背包容量須為 1 至 1000 格。");
        CharacterId = characterId;
        Capacity = capacity;
    }

    public int Count(string itemId)
    {
        ValidateItemId(itemId);
        return _stacks.Where(s => s.ItemId == itemId).Sum(s => s.Quantity);
    }

    /// <summary>原子發放：空間不足時整批不發放並回傳 false。</summary>
    public bool TryAdd(string itemId, int quantity, int maxStack)
    {
        ValidateItemId(itemId);
        if (quantity <= 0) throw new InvalidDataException("發放數量須為正整數。");
        if (maxStack <= 0) throw new InvalidDataException("堆疊上限須為正整數。");

        var simulated = _stacks.ToList();
        var remaining = quantity;
        for (var i = 0; i < simulated.Count && remaining > 0; i++)
        {
            var stack = simulated[i];
            if (stack.ItemId != itemId || stack.MaxStack != maxStack || stack.Quantity >= maxStack) continue;
            var moved = Math.Min(maxStack - stack.Quantity, remaining);
            simulated[i] = stack with { Quantity = stack.Quantity + moved };
            remaining -= moved;
        }
        while (remaining > 0)
        {
            if (simulated.Count >= Capacity) return false;
            var moved = Math.Min(maxStack, remaining);
            simulated.Add(new ItemStack(itemId, moved, maxStack));
            remaining -= moved;
        }

        _stacks.Clear();
        _stacks.AddRange(simulated);
        Version++;
        return true;
    }

    public void Add(string itemId, int quantity, int maxStack)
    {
        if (!TryAdd(itemId, quantity, maxStack))
            throw new InvalidOperationException("背包空間不足，物品未發放。");
    }

    /// <summary>原子消耗：數量不足時整批不扣除並回傳 false。</summary>
    public bool TryRemove(string itemId, int quantity)
    {
        ValidateItemId(itemId);
        if (quantity <= 0) throw new InvalidDataException("消耗數量須為正整數。");
        if (Count(itemId) < quantity) return false;

        var simulated = _stacks.ToList();
        var remaining = quantity;
        for (var i = simulated.Count - 1; i >= 0 && remaining > 0; i--)
        {
            var stack = simulated[i];
            if (stack.ItemId != itemId) continue;
            var moved = Math.Min(stack.Quantity, remaining);
            remaining -= moved;
            if (moved == stack.Quantity) simulated.RemoveAt(i);
            else simulated[i] = stack with { Quantity = stack.Quantity - moved };
        }

        _stacks.Clear();
        _stacks.AddRange(simulated);
        Version++;
        return true;
    }

    public void Remove(string itemId, int quantity)
    {
        if (!TryRemove(itemId, quantity))
            throw new InvalidOperationException("物品數量不足，未扣除。");
    }

    /// <summary>裝備一件物品。欄位已有裝備時須先卸裝，避免交換過程遺失物品。</summary>
    public void Equip(string slot, string itemId)
    {
        ValidateSlot(slot);
        ValidateItemId(itemId);
        if (_equipment.ContainsKey(slot))
            throw new InvalidOperationException("裝備欄位已有物品，請先卸裝。");
        if (!TryRemove(itemId, 1))
            throw new InvalidOperationException("背包中沒有可裝備的物品。");
        _equipment[slot] = itemId;
        Version++;
    }

    /// <summary>卸裝回背包。背包已滿時裝備保留在原欄位。</summary>
    public void Unequip(string slot, int maxStack = 1)
    {
        ValidateSlot(slot);
        if (!_equipment.TryGetValue(slot, out var itemId))
            throw new InvalidOperationException("裝備欄位是空的。");
        if (!TryAdd(itemId, 1, maxStack))
            throw new InvalidOperationException("背包空間不足，裝備未卸下。");
        _equipment.Remove(slot);
        Version++;
    }

    public InventorySnapshot Snapshot() => new(
        CharacterId,
        Capacity,
        Version,
        _stacks.ToArray(),
        new Dictionary<string, string>(_equipment, StringComparer.Ordinal));

    public static Inventory FromSnapshot(InventorySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var inventory = new Inventory(snapshot.CharacterId, snapshot.Capacity);
        if (snapshot.Stacks.Length > snapshot.Capacity)
            throw new InvalidDataException("背包快照格數超過容量。");
        foreach (var stack in snapshot.Stacks)
        {
            ValidateItemId(stack.ItemId);
            if (stack.Quantity <= 0 || stack.MaxStack <= 0 || stack.Quantity > stack.MaxStack)
                throw new InvalidDataException("背包快照含無效堆疊。");
            inventory._stacks.Add(stack);
        }
        foreach (var (slot, itemId) in snapshot.Equipment)
        {
            ValidateSlot(slot);
            ValidateItemId(itemId);
            inventory._equipment[slot] = itemId;
        }
        inventory.Version = snapshot.Version;
        return inventory;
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
