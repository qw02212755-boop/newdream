using WloEngine.Domain;

namespace WloEngine.Application;

/// <summary>權威操作結果。失敗時不應有部分寫入；VersionConflict 可由客戶端重新同步後重試。</summary>
public sealed record OperationResult(bool Succeeded, string? ErrorCode = null, string? Message = null)
{
    public static OperationResult Ok() => new(true);
    public static OperationResult Fail(string errorCode, string message) => new(false, errorCode, message);
}

/// <summary>背包儲存邊界。實作須在同一交易內檢查版本、冪等鍵並保存快照。</summary>
public interface IInventoryStore
{
    Task<Inventory?> LoadAsync(Guid characterId, CancellationToken cancellationToken = default);
    Task SaveAsync(Inventory inventory, long expectedVersion, Guid requestId,
        CancellationToken cancellationToken = default);
}

/// <summary>任務儲存邊界。領獎須與背包發放同交易，避免重領或先扣後失敗。</summary>
public interface IQuestStore
{
    Task<QuestBook?> LoadAsync(Guid characterId, CancellationToken cancellationToken = default);
    Task SaveAsync(Guid characterId, QuestBook quests, Guid requestId,
        CancellationToken cancellationToken = default);
}

/// <summary>戰鬥工作階段邊界。未來可由單機記憶體換成資料庫或 Orleans grain，Domain 規則不變。</summary>
public interface IBattleSessionStore
{
    Task<BattleSession?> LoadAsync(Guid battleId, CancellationToken cancellationToken = default);
    Task<Guid?> GetOwnerAsync(Guid battleId, CancellationToken cancellationToken = default);
    Task<Guid?> GetCharacterAsync(Guid battleId, CancellationToken cancellationToken = default);
    Task SaveAsync(BattleSession session, long expectedVersion, Guid? ownerAccountId = null,
        Guid? characterId = null, CancellationToken cancellationToken = default);
}

/// <summary>冪等紀錄邊界：相同請求重送時回傳原結果，不重複發獎、扣物或結算。</summary>
public interface IIdempotencyStore
{
    Task<bool> TryRecordAsync(Guid requestId, string operation,
        CancellationToken cancellationToken = default);
}
