using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;

namespace WloEngine.Infrastructure;

public sealed class CharacterStore(IDbContextFactory<GameDbContext> factory) : ICharacterStore
{
    public async Task<int> SaveAsync(CharacterInstance instance, int revision)
    {
        await using var db = await factory.CreateDbContextAsync();
        string key = instance.Id.ToString();
        var row = await db.Characters.FindAsync(key);
        if ((row?.Revision ?? 0) != revision) throw new InvalidOperationException("實例版本已變更。");
        if (row == null)
        {
            row = new OwnedCharacter { Id = key, Snapshot = "" };
            db.Characters.Add(row);
        }
        row.Snapshot = JsonSerializer.Serialize(instance);
        row.Revision++;
        await db.SaveChangesAsync();
        return row.Revision;
    }

    public async Task<(CharacterInstance Instance, int Revision)> LoadAsync(Guid id)
    {
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Characters.FindAsync(id.ToString()) ?? throw new KeyNotFoundException("無此角色。");
        return (JsonSerializer.Deserialize<CharacterInstance>(row.Snapshot)
            ?? throw new InvalidDataException("角色資料錯誤。"), row.Revision);
    }
}
