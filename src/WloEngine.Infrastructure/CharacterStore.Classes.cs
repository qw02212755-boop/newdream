using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;

namespace WloEngine.Infrastructure;

public interface IEntryServiceFactory
{
    IEntryServices Bind(GameDbContext transactionContext);
}

public sealed partial class CharacterStore
{
    private static async Task<ClassCatalog> ReadCatalog(GameDbContext db)
    {
        var json = await db.Database.SqlQueryRaw<string>("SELECT Data AS Value FROM PlayerClassCatalog").SingleOrDefaultAsync();
        return json == null ? ClassDefaults.Read() : JsonSerializer.Deserialize<ClassCatalog>(json)!;
    }

    public async Task<ClassCatalog> ReadAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await ReadCatalog(db);
    }

    public async Task<ClassCatalog> UpdateAsync(ClassCatalog value)
    {
        value.Validate();
        await using var db = await factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var current = await ReadCatalog(db);
        if (current.Version != value.Version) throw new InvalidOperationException("職業資料版本已變更，請重新載入。");
        if (current.Classes.Any(c => !value.Classes.Any(x => x.Id == c.Id)))
            throw new InvalidDataException("已建立的職業識別碼不得移除。");
        var next = value with { Version = checked(value.Version + 1) };
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO PlayerClassCatalog VALUES (1,{next.Version},{JsonSerializer.Serialize(next)})
            ON CONFLICT(Id) DO UPDATE SET Version=excluded.Version, Data=excluded.Data
            """);
        await tx.CommitAsync();
        return next;
    }

    public async Task<ClassHistory[]> HistoryAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var rows = await db.Database.SqlQueryRaw<HistoryRow>("SELECT Player,BeforeJson,AfterJson FROM PlayerClassHistory ORDER BY rowid DESC").ToArrayAsync();
        return rows.Select(r => new ClassHistory(Guid.Parse(r.Player), r.BeforeJson, r.AfterJson)).ToArray();
    }
    private record HistoryRow(string Player, string BeforeJson, string AfterJson);

    public async Task<EntryRecord> EnterAsync(Guid player, int revision, int catalogVersion, Guid request, string target)
    {
        if (services == null) throw new InvalidOperationException("正式入職已阻擋，缺少任務、神官、背包及卸裝服務。");
        await using var db = await factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var ports = services.Bind(db);
        if (ports is SandboxEntry) throw new InvalidOperationException("正式入職禁止使用沙盒。");
        var row = await db.Characters.FindAsync(player.ToString()) ?? throw new InvalidOperationException("找不到角色。");
        var actor = JsonSerializer.Deserialize<CharacterInstance>(row.Snapshot)!;
        if (actor.Entry is { } prior && prior.RequestId == request && prior.Class.Id == target) return prior;
        var config = await ReadCatalog(db);
        if (row.Revision != revision || config.Version != catalogVersion) throw new InvalidOperationException("角色或職業資料版本已變更。");
        var conditions = await ports.InspectAsync(player, config.Rules);
        var next = PlayerClassChange.Preview(actor, config, target, conditions, request);
        var after = JsonSerializer.Serialize(next);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO PlayerClassHistory VALUES ({row.Id},{request.ToString()},{row.Snapshot},{after})
            """);
        row.Snapshot = after;
        row.Revision++;
        await db.SaveChangesAsync();
        await ports.UnequipAsync(player);
        await ports.GrantAsync(player, next.Entry!.Cloak);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return next.Entry;
    }
}
