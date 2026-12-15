namespace WloEngine.Domain;

public enum QuestState
{
    NotAccepted,
    InProgress,
    ReadyToClaim,
    Claimed,
    Abandoned,
    Expired
}

/// <summary>任務定義。正式內容由資料定義載入，此型別只承載已驗證的規則快照。</summary>
public sealed record QuestDefinition(
    string Id,
    string Name,
    int RequiredProgress,
    string? RewardItemId = null,
    int RewardQuantity = 0,
    int RewardMaxStack = 1,
    bool Repeatable = false)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id != Id.Trim() || Id.Length > 100 ||
            string.IsNullOrWhiteSpace(Name) || RequiredProgress <= 0)
            throw new InvalidDataException("任務識別、名稱或目標進度無效。");
        if (RewardItemId == null && RewardQuantity != 0)
            throw new InvalidDataException("沒有獎勵物品時獎勵數量須為 0。");
        if (RewardItemId != null && (RewardQuantity <= 0 || RewardMaxStack <= 0))
            throw new InvalidDataException("獎勵數量與堆疊上限須為正整數。");
    }
}

/// <summary>
/// 單一任務進度。領獎與背包發放綁在同一步驟：
/// 背包滿時維持可交付狀態，不先切換狀態再失敗。
/// </summary>
public sealed class QuestProgress
{
    public string QuestId { get; }
    public QuestState State { get; private set; } = QuestState.NotAccepted;
    public int Progress { get; private set; }
    public long Version { get; private set; }

    public QuestProgress(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId)) throw new InvalidDataException("缺少任務識別碼。");
        QuestId = questId.Trim();
    }

    public void Accept(QuestDefinition definition)
    {
        CheckDefinition(definition);
        if (State is not (QuestState.NotAccepted or QuestState.Abandoned) &&
            !(State == QuestState.Claimed && definition.Repeatable))
            throw new InvalidOperationException("任務目前狀態不可接取。");
        State = QuestState.InProgress;
        Progress = 0;
        Version++;
    }

    public void Advance(QuestDefinition definition, int amount)
    {
        CheckDefinition(definition);
        if (amount <= 0) throw new InvalidDataException("任務進度增量須為正整數。");
        if (State != QuestState.InProgress)
            throw new InvalidOperationException("任務不在進行中，無法累積進度。");
        Progress = Math.Min(definition.RequiredProgress, checked(Progress + amount));
        if (Progress >= definition.RequiredProgress) State = QuestState.ReadyToClaim;
        Version++;
    }

    /// <summary>領獎。回傳 false 代表背包空間不足，任務仍可交付；已領獎會擲出例外防重領。</summary>
    public bool Claim(QuestDefinition definition, Inventory inventory)
    {
        CheckDefinition(definition);
        ArgumentNullException.ThrowIfNull(inventory);
        if (State == QuestState.Claimed)
            throw new InvalidOperationException("任務獎勵已領取，不得重複領獎。");
        if (State != QuestState.ReadyToClaim)
            throw new InvalidOperationException("任務尚未完成，無法領獎。");
        if (definition.RewardItemId != null &&
            !inventory.TryAdd(definition.RewardItemId, definition.RewardQuantity, definition.RewardMaxStack))
            return false;
        State = QuestState.Claimed;
        Version++;
        return true;
    }

    public void Abandon()
    {
        if (State is not (QuestState.InProgress or QuestState.ReadyToClaim))
            throw new InvalidOperationException("任務目前狀態不可放棄。");
        State = QuestState.Abandoned;
        Progress = 0;
        Version++;
    }

    public void Expire()
    {
        if (State is QuestState.Claimed or QuestState.Expired)
            throw new InvalidOperationException("已領獎或已過期的任務不可再過期。");
        State = QuestState.Expired;
        Version++;
    }

    /// <summary>由持久化快照還原。只供儲存層使用，不繞過正式狀態轉換。</summary>
    public static QuestProgress Restore(string questId, QuestState state, int progress, long version)
    {
        if (progress < 0 || version < 0) throw new InvalidDataException("任務快照進度或版本無效。");
        return new QuestProgress(questId) { State = state, Progress = progress, Version = version };
    }

    private void CheckDefinition(QuestDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();
        if (definition.Id != QuestId)
            throw new InvalidDataException("任務定義與進度識別碼不符。");
    }
}

/// <summary>角色的任務簿，以任務識別碼索引進度。</summary>
public sealed class QuestBook
{
    private readonly Dictionary<string, QuestProgress> _quests = new(StringComparer.Ordinal);

    public IReadOnlyCollection<QuestProgress> All => _quests.Values;
    public QuestProgress GetOrCreate(string questId)
    {
        if (!_quests.TryGetValue(questId, out var progress))
        {
            progress = new QuestProgress(questId);
            _quests[questId] = progress;
        }
        return progress;
    }

    public QuestProgress? Find(string questId) =>
        _quests.TryGetValue(questId, out var progress) ? progress : null;

    public static QuestBook Restore(IEnumerable<QuestProgress> quests)
    {
        var book = new QuestBook();
        foreach (var quest in quests)
        {
            if (!book._quests.TryAdd(quest.QuestId, quest))
                throw new InvalidDataException("任務快照含重複任務。");
        }
        return book;
    }
}
