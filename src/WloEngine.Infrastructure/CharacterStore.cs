using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;

namespace WloEngine.Infrastructure;

public sealed partial class CharacterStore(IDbContextFactory<GameDbContext> factory, IEntryServiceFactory? services = null) : ICharacterStore, IPlayerClasses
{
    public async Task<int> SaveAsync(CharacterInstance instance, int revision)
    {
        await using var db = await factory.CreateDbContextAsync();
        string key = instance.Id.ToString();
        var row = await db.Characters.FindAsync(key);
        if ((row?.Revision ?? 0) != revision) throw new InvalidOperationException("實例版本已變更。");
        var original = row == null ? null : JsonSerializer.Deserialize<CharacterInstance>(row.Snapshot);
        if (original?.Entry != instance.Entry || (original != null && original.Plan.ClassId != instance.Plan.ClassId))
            throw new InvalidOperationException("請透過專用入職交易變更職業。");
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
        var actor = JsonSerializer.Deserialize<CharacterInstance>(row.Snapshot)
            ?? throw new InvalidDataException("角色資料錯誤。");
        if (await new EfGameplayStore(factory).LoadAsync(id) is { } bag) actor.BindBag(bag);
        return (actor, row.Revision);
    }
}
