using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;

namespace WloEngine.Infrastructure;

public sealed class SqliteContentStore(IDbContextFactory<GameDbContext> factory) : IContentStore
{
    private static ContentDefinition Decode(DefinitionRow row) =>
        JsonSerializer.Deserialize<ContentDefinition>(row.Json)
        ?? throw new InvalidDataException($"資料庫定義 {row.Id} 無法讀取。");

    public async Task<ContentDefinition[]> ReadAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return (await db.Definitions.AsNoTracking().ToListAsync()).Select(Decode).ToArray();
    }

    public async Task UpdateAsync(Func<ContentDefinition[], ContentDefinition[]> change)
    {
        await using var db = await factory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var rows = await db.Definitions.ToDictionaryAsync(x => x.Id);
        var batch = change(rows.Values.Select(Decode).ToArray());
        foreach (var item in batch)
        {
            var json = JsonSerializer.Serialize(item);
            if (rows.TryGetValue(item.Id, out var row))
                row.Json = json;
            else
                db.Definitions.Add(new DefinitionRow { Id = item.Id, Json = json });
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
