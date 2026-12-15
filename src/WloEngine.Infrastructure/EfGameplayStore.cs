using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WloEngine.Application;
using WloEngine.Domain;

namespace WloEngine.Infrastructure;

/// <summary>
/// EF Core / SQLite 持久化實作。背包與戰鬥以應用程式管理的版本欄位做樂觀並行控制；
/// 版本不符時擲出 DbUpdateConcurrencyException，呼叫端重新同步後再試，不靜默覆寫。
/// </summary>
public sealed class EfGameplayStore(IDbContextFactory<GameDbContext> factory)
    : IInventoryStore, IQuestStore, IBattleSessionStore, IIdempotencyStore,
      IAccountStore, ICharacterProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // ---- 背包 ----
    public async Task<Inventory?> LoadAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Inventories.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CharacterId == characterId, cancellationToken);
        return row == null ? null
            : Inventory.FromSnapshot(JsonSerializer.Deserialize<InventorySnapshot>(row.Json, JsonOptions)!);
    }

    public async Task SaveAsync(Inventory inventory, long expectedVersion, Guid requestId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryRecordCoreAsync(db, requestId, "inventory.save", cancellationToken))
            return; // 重送：原操作已完成，不重複寫入。
        var row = await db.Inventories.SingleOrDefaultAsync(
            x => x.CharacterId == inventory.CharacterId, cancellationToken);
        var json = JsonSerializer.Serialize(inventory.Snapshot(), JsonOptions);
        if (row == null)
        {
            if (expectedVersion != 0 && inventory.Version != expectedVersion)
                throw new DbUpdateConcurrencyException("背包版本衝突，請重新同步。");
            db.Inventories.Add(new InventoryRow
            {
                CharacterId = inventory.CharacterId,
                Version = inventory.Version,
                Json = json
            });
        }
        else
        {
            if (row.Version != expectedVersion)
                throw new DbUpdateConcurrencyException("背包版本衝突，請重新同步。");
            row.Version = inventory.Version;
            row.Json = json;
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // ---- 任務 ----
    async Task<QuestBook?> IQuestStore.LoadAsync(Guid characterId, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var rows = await db.Quests.AsNoTracking()
            .Where(x => x.CharacterId == characterId).ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : QuestBook.Restore(rows.Select(r =>
            QuestProgress.Restore(r.QuestId, Enum.Parse<QuestState>(r.State), r.Progress, r.Version)));
    }

    async Task IQuestStore.SaveAsync(Guid characterId, QuestBook quests, Guid requestId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(quests);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryRecordCoreAsync(db, requestId, "quest.save", cancellationToken))
            return;
        var existing = await db.Quests.Where(x => x.CharacterId == characterId)
            .ToListAsync(cancellationToken);
        db.Quests.RemoveRange(existing);
        foreach (var quest in quests.All)
        {
            db.Quests.Add(new QuestRow
            {
                CharacterId = characterId,
                QuestId = quest.QuestId,
                State = quest.State.ToString(),
                Progress = quest.Progress,
                Version = quest.Version
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // ---- 戰鬥 ----
    async Task<BattleSession?> IBattleSessionStore.LoadAsync(Guid battleId,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Battles.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == battleId, cancellationToken);
        return row == null ? null
            : BattleSession.Restore(
                JsonSerializer.Deserialize<BattleSessionSnapshot>(row.Json, JsonOptions)!);
    }

    async Task<Guid?> IBattleSessionStore.GetOwnerAsync(Guid battleId,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Battles.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == battleId, cancellationToken);
        return row?.OwnerAccountId;
    }

    async Task<Guid?> IBattleSessionStore.GetCharacterAsync(Guid battleId,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Battles.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == battleId, cancellationToken);
        return row?.CharacterId;
    }

    async Task IBattleSessionStore.SaveAsync(BattleSession session, long expectedVersion,
        Guid? ownerAccountId, Guid? characterId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Battles.SingleOrDefaultAsync(x => x.Id == session.Id, cancellationToken);
        var json = JsonSerializer.Serialize(session.SnapshotState(), JsonOptions);
        if (row == null)
        {
            db.Battles.Add(new BattleRow
            {
                Id = session.Id,
                OwnerAccountId = ownerAccountId,
                CharacterId = characterId,
                Version = session.Version,
                Json = json,
                UpdatedAt = DateTimeOffset.UtcNow
            });
        }
        else
        {
            if (row.Version != expectedVersion)
                throw new DbUpdateConcurrencyException("戰鬥版本衝突，請重新同步。");
            row.Version = session.Version;
            row.Json = json;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            if (ownerAccountId != null) row.OwnerAccountId = ownerAccountId;
            if (characterId != null) row.CharacterId = characterId;
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    // ---- 冪等 ----
    public async Task<bool> TryRecordAsync(Guid requestId, string operation,
        CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var recorded = await TryRecordCoreAsync(db, requestId, operation, cancellationToken);
        if (recorded) await db.SaveChangesAsync(cancellationToken);
        return recorded;
    }

    private static async Task<bool> TryRecordCoreAsync(GameDbContext db, Guid requestId,
        string operation, CancellationToken cancellationToken)
    {
        if (requestId == Guid.Empty) return true; // 未提供冪等鍵時不阻擋，但正式呼叫端應提供。
        if (await db.IdempotencyRecords.AnyAsync(x => x.RequestId == requestId, cancellationToken))
            return false;
        db.IdempotencyRecords.Add(new IdempotencyRow
        {
            RequestId = requestId,
            Operation = operation,
            CreatedAt = DateTimeOffset.UtcNow
        });
        return true;
    }

    // ---- 帳號 ----
    async Task<StoredAccount?> IAccountStore.FindByUsernameAsync(string normalizedUsername,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Username == normalizedUsername, cancellationToken);
        return row == null ? null : ToStored(row);
    }

    async Task<StoredAccount?> IAccountStore.FindByIdAsync(Guid accountId,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == accountId, cancellationToken);
        return row == null ? null : ToStored(row);
    }

    async Task<bool> IAccountStore.TryCreateAsync(StoredAccount account,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        if (await db.Accounts.AnyAsync(x => x.Username == account.Username, cancellationToken))
            return false;
        db.Accounts.Add(new AccountRow
        {
            Id = account.Id,
            Username = account.Username,
            PasswordHash = account.PasswordHash,
            Role = account.Role,
            CreatedAt = account.CreatedAt
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }

    async Task IAccountStore.CreateSessionAsync(string tokenHash, Guid accountId,
        DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        db.Sessions.Add(new SessionRow
        {
            TokenHash = tokenHash,
            AccountId = accountId,
            ExpiresAt = expiresAt,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    async Task<StoredAccount?> IAccountStore.FindBySessionAsync(string tokenHash, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var session = await db.Sessions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.TokenHash == tokenHash, cancellationToken);
        if (session == null || session.ExpiresAt <= now) return null;
        var row = await db.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == session.AccountId, cancellationToken);
        return row == null ? null : ToStored(row);
    }

    async Task IAccountStore.DeleteSessionAsync(string tokenHash, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var session = await db.Sessions.SingleOrDefaultAsync(
            x => x.TokenHash == tokenHash, cancellationToken);
        if (session != null)
        {
            db.Sessions.Remove(session);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static StoredAccount ToStored(AccountRow row) =>
        new(row.Id, row.Username, row.PasswordHash, row.Role, row.CreatedAt);

    // ---- 角色 ----
    async Task<CharacterProfile> ICharacterProfileStore.CreateAsync(Guid accountId, string name,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 32)
            throw new InvalidDataException("角色名稱須為 1 至 32 個字元。");
        var profile = new CharacterProfile(Guid.NewGuid(), accountId, name.Trim(),
            DateTimeOffset.UtcNow);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        db.CharacterProfiles.Add(new CharacterProfileRow
        {
            Id = profile.Id,
            AccountId = profile.AccountId,
            Name = profile.Name,
            CreatedAt = profile.CreatedAt
        });
        await db.SaveChangesAsync(cancellationToken);
        return profile;
    }

    async Task<IReadOnlyList<CharacterProfile>> ICharacterProfileStore.ListByAccountAsync(
        Guid accountId, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        // SQLite 不支援 DateTimeOffset 排序，先載入再於記憶體排序。
        var rows = await db.CharacterProfiles.AsNoTracking()
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);
        return rows.OrderBy(r => r.CreatedAt).Select(ToProfile).ToArray();
    }

    async Task<CharacterProfile?> ICharacterProfileStore.FindAsync(Guid characterId,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.CharacterProfiles.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == characterId, cancellationToken);
        return row == null ? null : ToProfile(row);
    }

    async Task ICharacterProfileStore.SaveStateAsync(CharacterProfile profile,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.CharacterProfiles.SingleOrDefaultAsync(
            x => x.Id == profile.Id, cancellationToken)
            ?? throw new InvalidOperationException("角色不存在。");
        row.MapId = profile.MapId;
        row.X = profile.X;
        row.Y = profile.Y;
        row.Level = profile.Level;
        row.Experience = profile.Experience;
        row.Currency = profile.Currency;
        row.ActiveBattleId = profile.ActiveBattleId;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static CharacterProfile ToProfile(CharacterProfileRow row) => new(
        row.Id, row.AccountId, row.Name, row.CreatedAt, row.MapId, row.X, row.Y,
        row.Level, row.Experience, row.Currency, row.ActiveBattleId);
}

public static class GameplayPersistenceExtensions
{
    /// <summary>註冊遊戲資料庫與持久化服務。Admin 與 Server 共用同一組註冊。</summary>
    public static IServiceCollection AddGameplayPersistence(this IServiceCollection services,
        string connectionString)
    {
        services.AddDbContextFactory<GameDbContext>(options => options.UseSqlite(connectionString));
        services.AddSingleton<EfGameplayStore>();
        services.AddSingleton<IInventoryStore>(sp => sp.GetRequiredService<EfGameplayStore>());
        services.AddSingleton<IQuestStore>(sp => sp.GetRequiredService<EfGameplayStore>());
        services.AddSingleton<IBattleSessionStore>(sp => sp.GetRequiredService<EfGameplayStore>());
        services.AddSingleton<IIdempotencyStore>(sp => sp.GetRequiredService<EfGameplayStore>());
        services.AddSingleton<IAccountStore>(sp => sp.GetRequiredService<EfGameplayStore>());
        services.AddSingleton<ICharacterProfileStore>(sp => sp.GetRequiredService<EfGameplayStore>());
        services.AddSingleton<AuthService>();
        return services;
    }
}
